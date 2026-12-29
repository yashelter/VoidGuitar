using System.Diagnostics;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

public enum AudioAnalysisMode
{
    TunerOnly = 0,
    SingleNote = 1,
    ChordVerification = 2,
    ArpeggioCheck = 3
}

public readonly record struct LivePitchReading(
    bool HasPitch,
    float FrequencyHz,
    int MidiNote,
    string NoteName,
    string PitchClass,
    float CentsOffset,
    float Confidence,
    double ProcessingTimeMs,
    long SamplePosition);

[System.Runtime.CompilerServices.InlineArray(12)]
public struct ChromaSnapshot
{
    private float _first;
    public readonly int Length => 12;
}

public readonly record struct LiveChordVerificationResult(
    ChordRecognitionResult Recognition,
    ChromaSnapshot ChromaSnapshot,
    double ProcessingTimeMs,
    long SamplePosition);

/// <summary>
/// Unified real-time audio analysis pipeline connecting <see cref="IAudioInputService"/> with
/// <see cref="SignalLevelAnalyzer"/>, <see cref="NoiseFloorCalibrator"/>, <see cref="SpectralFluxOnsetDetector"/>
/// (with <see cref="MetronomeBlankingWindow"/>), <see cref="YinPitchDetector"/>,
/// <see cref="ChordRecognitionEngine"/>, and <see cref="ArpeggioChordChecker"/>.
/// Pre-allocates ring and analysis buffers so hot frame processing performs zero heap allocations.
/// </summary>
public sealed class LiveAudioAnalysisSession : IAsyncDisposable
{
    private const float TUNER_SUSTAIN_GATE_REDUCTION_DB = 12f;
    private const float TUNER_SUSTAIN_NOISE_MARGIN_DB = 3f;
    private const float TUNER_SUSTAIN_MIN_CONFIDENCE = 0.70f;
    private const double TUNER_SUSTAIN_RELEASE_SECONDS = 0.35;

    private readonly IAudioInputService _inputService;
    private readonly SignalLevelAnalyzer _levelAnalyzer;
    private readonly NoiseFloorCalibrator _noiseCalibrator;
    private readonly SpectralFluxOnsetDetector _onsetDetector;
    private readonly YinPitchDetector _pitchDetector;
    private readonly ChromaFeatureExtractor _chromaExtractor;
    private readonly ChordRecognitionEngine _chordEngine;

    private readonly float[] _ringBuffer;
    private readonly float[] _analysisLinearBuffer;
    private bool _pendingChordOnset;
    private readonly Lock _sync = new();

    private int _ringWriteIndex;
    private int _samplesFilled;
    private int _samplesSinceLastAnalysis;
    private int _tunerSustainSamplesRemaining;
    private float _tunerHpfX1;
    private float _tunerHpfX2;
    private float _tunerHpfY1;
    private float _tunerHpfY2;
    private int _tunerHpfSampleRate;
    private float _tunerHpfB0;
    private float _tunerHpfB1;
    private float _tunerHpfB2;
    private float _tunerHpfA1;
    private float _tunerHpfA2;
    private bool _isAttached;
    private bool _chordConfirmedForCurrentOnset;
    private string? _lastConfirmedTargetName;

    public LiveAudioAnalysisSession(
        IAudioInputService inputService,
        MetronomeBlankingWindow? blankingWindow = null,
        NoiseFloorCalibrator? noiseCalibrator = null,
        int analysisFftSize = 8192,
        int analysisHopSamples = 1024)
    {
        ArgumentNullException.ThrowIfNull(inputService);
        if (analysisFftSize is not (4096 or 8192))
        {
            throw new ArgumentOutOfRangeException(nameof(analysisFftSize), "Use 4096 or 8192.");
        }

        if (analysisHopSamples <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(analysisHopSamples));
        }

        _inputService = inputService;
        _levelAnalyzer = new SignalLevelAnalyzer();
        _noiseCalibrator = noiseCalibrator ?? new NoiseFloorCalibrator();
        BlankingWindow = blankingWindow ?? new MetronomeBlankingWindow();
        _onsetDetector = new SpectralFluxOnsetDetector(1024, 512, _noiseCalibrator, BlankingWindow);
        _pitchDetector = new YinPitchDetector();
        _chromaExtractor = new ChromaFeatureExtractor(analysisFftSize);
        _chordEngine = new ChordRecognitionEngine(analysisFftSize, noiseGate: _noiseCalibrator, blankingWindow: BlankingWindow);

        AnalysisHopSamples = analysisHopSamples;
        _ringBuffer = new float[analysisFftSize];
        _analysisLinearBuffer = new float[analysisFftSize];
    }

    public IAudioInputService InputService => _inputService;
    public NoiseFloorCalibrator NoiseCalibrator => _noiseCalibrator;
    public MetronomeBlankingWindow BlankingWindow { get; }
    public YinPitchDetector PitchDetector => _pitchDetector;
    public ChordRecognitionEngine ChordEngine => _chordEngine;
    public int AnalysisHopSamples { get; }

    public AudioAnalysisMode Mode { get; set; } = AudioAnalysisMode.TunerOnly;
    public ChordRecognitionTarget? TargetChord { get; set; }
    public ChordVerificationMode VerificationMode { get; set; } = ChordVerificationMode.Fast;
    public ArpeggioChordChecker? ArpeggioChecker { get; set; }

    public bool IsAttached
    {
        get
        {
            lock (_sync)
            {
                return _isAttached;
            }
        }
    }

    public double LastProcessingTimeMs { get; private set; }
    public SignalLevelMetrics LatestLevel { get; private set; } = SignalLevelMetrics.Silence;
    public LivePitchReading LatestPitch { get; private set; }
    public ChordRecognitionResult? LatestChordResult { get; private set; }

    public event Action<SignalLevelMetrics>? LevelUpdated;
    public event Action<OnsetDetectionResult>? OnsetDetected;
    public event Action<LivePitchReading>? PitchDetected;
    public event Action<LiveChordVerificationResult>? ChordEvaluated;
    public event Action<ArpeggioCheckState>? ArpeggioUpdated;
    public event Action<float>? NoiseFloorCalibrated;

    public void Attach()
    {
        lock (_sync)
        {
            if (_isAttached)
            {
                return;
            }

            _inputService.AudioFrameReceived += OnAudioFrameReceived;
            _isAttached = true;
        }
    }

    public void Detach()
    {
        lock (_sync)
        {
            if (!_isAttached)
            {
                return;
            }

            _inputService.AudioFrameReceived -= OnAudioFrameReceived;
            _isAttached = false;
        }
    }

    public async Task StartAsync(int preferredSampleRate = 48000, CancellationToken cancellationToken = default)
    {
        Attach();
        await _inputService.StartAsync(preferredSampleRate, cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _inputService.StopAsync(cancellationToken);
        Detach();
    }

    public void BeginNoiseFloorCalibration(double durationSeconds = 3.0)
    {
        int sr = _inputService.SampleRate > 0 ? _inputService.SampleRate : 48000;
        lock (_sync)
        {
            _noiseCalibrator.BeginCalibration(durationSeconds, sr);
        }
    }

    public void ApplyCalibration(
        double noiseFloorDb,
        double gateMarginDb,
        double onsetSensitivity,
        double confidenceThreshold,
        bool useMetronomeBlanking,
        double measuredLatencyMs = 0)
    {
        float clampedSensitivity = Math.Clamp((float)onsetSensitivity, 0.1f, 1.0f);
        float clampedConfidence = Math.Clamp((float)confidenceThreshold, 0.40f, 0.95f);

        lock (_sync)
        {
            _noiseCalibrator.ApplyManualCalibration((float)noiseFloorDb, (float)gateMarginDb);
            float gateDb = _noiseCalibrator.NoiseGateDb;

            _pitchDetector.NoiseGateDb = gateDb;
            _chromaExtractor.NoiseGateDb = gateDb;
            _chordEngine.NoiseGateDb = gateDb;

            _onsetDetector.SensitivityMultiplier = 2.8f - clampedSensitivity * 1.4f;
            _onsetDetector.MinimumFluxThreshold = 3.0f - clampedSensitivity * 1.6f;

            _chordEngine.FastConfidenceThreshold = clampedConfidence;
            _chordEngine.StrictConfidenceThreshold = Math.Clamp(clampedConfidence + 0.06f, 0.45f, 0.98f);

            BlankingWindow.MeasuredLatency = TimeSpan.FromMilliseconds(measuredLatencyMs);
            BlankingWindow.Enabled = useMetronomeBlanking;
        }
    }

    public void UpdateTarget(ChordRecognitionTarget? targetChord, ArpeggioChordChecker? arpeggioChecker)
    {
        lock (_sync)
        {
            TargetChord = targetChord;
            ArpeggioChecker = arpeggioChecker;
            _pendingChordOnset = false;
            _chordEngine.ResetSustainGuard();
            _chordConfirmedForCurrentOnset = false;
            _lastConfirmedTargetName = null;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            Array.Clear(_ringBuffer);
            _pendingChordOnset = false;
            _ringWriteIndex = 0;
            _samplesFilled = 0;
            _samplesSinceLastAnalysis = 0;
            _tunerSustainSamplesRemaining = 0;
            _tunerHpfX1 = 0f;
            _tunerHpfX2 = 0f;
            _tunerHpfY1 = 0f;
            _tunerHpfY2 = 0f;
            _onsetDetector.Reset();
            _chordEngine.Reset();
            ArpeggioChecker?.Reset();
            LatestLevel = SignalLevelMetrics.Silence;
            LatestPitch = default;
            LatestChordResult = null;
            LastProcessingTimeMs = 0.0;
            _chordConfirmedForCurrentOnset = false;
            _lastConfirmedTargetName = null;
        }
    }

    /// <summary>
    /// Feeds an audio frame directly into the pipeline (can be invoked by <see cref="IAudioInputService"/> or deterministic tests).
    /// </summary>
    public void ProcessFrame(ReadOnlySpan<float> samples, int sampleRate, long samplePosition = -1)
    {
        if (samples.IsEmpty || sampleRate <= 0)
        {
            return;
        }

        long startTimestamp = Stopwatch.GetTimestamp();

        SignalLevelMetrics level;
        bool calibrationCompleted = false;
        float calibratedGateDb = 0f;

        OnsetDetectionResult onsetResult = default;
        bool hasOnsetEvent = false;

        LivePitchReading pitchEvent = default;
        bool hasPitchEvent = false;

        LiveChordVerificationResult chordEvent = default;
        bool hasChordEvent = false;

        ArpeggioCheckState? arpeggioState = null;

        lock (_sync)
        {
            level = _levelAnalyzer.Analyze(samples);
            LatestLevel = level;

            if (_noiseCalibrator.IsCalibrating)
            {
                calibrationCompleted = _noiseCalibrator.ProcessCalibrationFrame(samples);
                if (calibrationCompleted)
                {
                    calibratedGateDb = _noiseCalibrator.NoiseGateDb;
                    _pitchDetector.NoiseGateDb = calibratedGateDb;
                    _chromaExtractor.NoiseGateDb = calibratedGateDb;
                    _chordEngine.NoiseGateDb = calibratedGateDb;
                }
            }

            // Append into sliding ring buffer (in TunerOnly mode, stream through a continuous 42 Hz
            // 2nd-order Butterworth HPF to strip Android DC bias and <40 Hz handling rumble without edge transients)
            if (Mode == AudioAnalysisMode.TunerOnly)
            {
                EnsureTunerHpfCoefficientsLocked(sampleRate);
                float b0 = _tunerHpfB0, b1 = _tunerHpfB1, b2 = _tunerHpfB2, a1 = _tunerHpfA1, a2 = _tunerHpfA2;
                float x1 = _tunerHpfX1, x2 = _tunerHpfX2, y1 = _tunerHpfY1, y2 = _tunerHpfY2;
                for (int i = 0; i < samples.Length; i++)
                {
                    float x0 = samples[i];
                    float y0 = b0 * x0 + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                    x2 = x1;
                    x1 = x0;
                    y2 = y1;
                    y1 = y0;
                    _ringBuffer[_ringWriteIndex] = y0;
                    _ringWriteIndex = (_ringWriteIndex + 1) % _ringBuffer.Length;
                    if (_samplesFilled < _ringBuffer.Length)
                    {
                        _samplesFilled++;
                    }
                }

                _tunerHpfX1 = x1;
                _tunerHpfX2 = x2;
                _tunerHpfY1 = y1;
                _tunerHpfY2 = y2;
            }
            else
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    _ringBuffer[_ringWriteIndex] = samples[i];
                    _ringWriteIndex = (_ringWriteIndex + 1) % _ringBuffer.Length;
                    if (_samplesFilled < _ringBuffer.Length)
                    {
                        _samplesFilled++;
                    }
                }
            }

            _samplesSinceLastAnalysis += samples.Length;
            _tunerSustainSamplesRemaining = Mode == AudioAnalysisMode.TunerOnly
                ? Math.Max(0, _tunerSustainSamplesRemaining - samples.Length)
                : 0;

            if (Mode is AudioAnalysisMode.SingleNote or AudioAnalysisMode.ChordVerification)
            {
                onsetResult = _onsetDetector.ProcessFrame(samples, sampleRate, samplePosition);
                if (onsetResult.IsOnset)
                {
                    hasOnsetEvent = true;
                    if (Mode == AudioAnalysisMode.ChordVerification)
                    {
                        _pendingChordOnset = true;
                        _chordEngine.ResetSustainGuard();
                        _chordConfirmedForCurrentOnset = false;
                    }
                }
            }

            if (Mode == AudioAnalysisMode.ArpeggioCheck && ArpeggioChecker is not null)
            {
                arpeggioState = ArpeggioChecker.ProcessFrame(samples, sampleRate, samplePosition);
            }
            else if (_samplesSinceLastAnalysis >= AnalysisHopSamples)
            {
                _samplesSinceLastAnalysis %= AnalysisHopSamples;

                if (Mode is AudioAnalysisMode.TunerOnly or AudioAnalysisMode.SingleNote)
                {
                    int pitchWindowLen = Math.Min(4096, _samplesFilled);
                    if (pitchWindowLen >= 2048)
                    {
                        CopyTailToLinearLocked(pitchWindowLen);

                        _pitchDetector.NoiseGateDb = _noiseCalibrator.NoiseGateDb;
                        if (Mode == AudioAnalysisMode.TunerOnly && _tunerSustainSamplesRemaining > 0)
                        {
                            // Follow a plucked string below the opening gate while staying above ambient noise.
                            _pitchDetector.NoiseGateDb = Math.Min(
                                _noiseCalibrator.NoiseGateDb,
                                Math.Max(
                                    _noiseCalibrator.NoiseFloorDb + TUNER_SUSTAIN_NOISE_MARGIN_DB,
                                    _noiseCalibrator.NoiseGateDb - TUNER_SUSTAIN_GATE_REDUCTION_DB));
                        }

                        PitchDetectionResult pitch = _pitchDetector.Detect(
                            _analysisLinearBuffer.AsSpan(0, pitchWindowLen),
                            sampleRate);
                        if (Mode == AudioAnalysisMode.TunerOnly && pitch.HasPitch && pitch.Confidence >= TUNER_SUSTAIN_MIN_CONFIDENCE)
                        {
                            _tunerSustainSamplesRemaining = (int)(sampleRate * TUNER_SUSTAIN_RELEASE_SECONDS);
                        }

                        double elapsedMs = GetElapsedMs(startTimestamp);
                        pitchEvent = new LivePitchReading(
                            pitch.HasPitch,
                            pitch.FrequencyHz,
                            pitch.MidiNote,
                            pitch.NoteName,
                            pitch.PitchClass,
                            pitch.CentsOffset,
                            pitch.Confidence,
                            elapsedMs,
                            samplePosition);
                        LatestPitch = pitchEvent;
                        hasPitchEvent = true;
                    }
                }
                else if (Mode == AudioAnalysisMode.ChordVerification && _samplesFilled >= Math.Min(_ringBuffer.Length, 4096))
                {
                    int chordWindowLen = _samplesFilled >= _ringBuffer.Length ? _ringBuffer.Length : 4096;
                    CopyTailToLinearLocked(chordWindowLen);
                    ReadOnlySpan<float> win = _analysisLinearBuffer.AsSpan(0, chordWindowLen);

                    _chromaExtractor.NoiseGateDb = _noiseCalibrator.NoiseGateDb;
                    ChromaSnapshot snapshot = default;
                    _ = _chromaExtractor.Extract(win, sampleRate, snapshot);

                    ChordRecognitionResult rec = TargetChord is not null
                        ? _chordEngine.EvaluateWindow(win, sampleRate, TargetChord, VerificationMode)
                        : _chordEngine.ClassifyWindow(win, sampleRate, VerificationMode);

                    if (TargetChord is not null &&
                        !string.Equals(_lastConfirmedTargetName, TargetChord.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        _chordConfirmedForCurrentOnset = false;
                    }

                    if (rec.Status == ChordRecognitionStatus.NoSignal)
                    {
                        _chordConfirmedForCurrentOnset = false;
                        _lastConfirmedTargetName = null;
                    }
                    else if (rec.Status == ChordRecognitionStatus.Confirmed)
                    {
                        bool isFresh = !_chordConfirmedForCurrentOnset;
                        _chordConfirmedForCurrentOnset = true;
                        _lastConfirmedTargetName = rec.ExpectedChordName ?? rec.RecognizedChordName;
                        rec = rec with
                        {
                            IsFreshConfirmation = isFresh,
                            SustainGuardActive = !isFresh,
                            IsNewOnset = _pendingChordOnset
                        };
                    }

                    _pendingChordOnset = false;
                    double elapsedMs = GetElapsedMs(startTimestamp);
                    LatestChordResult = rec;
                    chordEvent = new LiveChordVerificationResult(
                        rec,
                        snapshot,
                        elapsedMs,
                        samplePosition);
                    hasChordEvent = true;
                }
            }

            LastProcessingTimeMs = GetElapsedMs(startTimestamp);
        }

        // Dispatch events outside lock
        LevelUpdated?.Invoke(level);
        if (calibrationCompleted)
        {
            NoiseFloorCalibrated?.Invoke(calibratedGateDb);
        }

        if (hasOnsetEvent)
        {
            OnsetDetected?.Invoke(onsetResult);
        }

        if (hasPitchEvent)
        {
            PitchDetected?.Invoke(pitchEvent);
        }

        if (hasChordEvent)
        {
            ChordEvaluated?.Invoke(chordEvent);
        }

        if (arpeggioState is not null)
        {
            ArpeggioUpdated?.Invoke(arpeggioState);
        }
    }

    private void OnAudioFrameReceived(AudioFrame frame)
    {
        ProcessFrame(frame.Samples.Span, frame.SampleRate, frame.SamplePosition);
    }

    private void CopyTailToLinearLocked(int length)
    {
        int start = (_ringWriteIndex - length + _ringBuffer.Length) % _ringBuffer.Length;
        int firstPart = Math.Min(length, _ringBuffer.Length - start);
        _ringBuffer.AsSpan(start, firstPart).CopyTo(_analysisLinearBuffer.AsSpan(0, firstPart));
        if (firstPart < length)
        {
            _ringBuffer.AsSpan(0, length - firstPart).CopyTo(_analysisLinearBuffer.AsSpan(firstPart, length - firstPart));
        }
    }

    private void EnsureTunerHpfCoefficientsLocked(int sampleRate)
    {
        if (_tunerHpfSampleRate == sampleRate)
        {
            return;
        }

        // 2nd-order Butterworth high-pass at 48 Hz (Q = 1/sqrt(2)): preserves Drop A (55 Hz) while cutting <30 Hz rumble
        double w0 = 2.0 * Math.PI * 48.0 / sampleRate;
        double cosW0 = Math.Cos(w0);
        double alpha = Math.Sin(w0) / Math.Sqrt(2.0);
        double a0 = 1.0 + alpha;

        _tunerHpfB0 = (float)(((1.0 + cosW0) * 0.5) / a0);
        _tunerHpfB1 = (float)(-(1.0 + cosW0) / a0);
        _tunerHpfB2 = (float)(((1.0 + cosW0) * 0.5) / a0);
        _tunerHpfA1 = (float)((-2.0 * cosW0) / a0);
        _tunerHpfA2 = (float)((1.0 - alpha) / a0);
        _tunerHpfSampleRate = sampleRate;
    }

    private static double GetElapsedMs(long startTimestamp)
        => (double)(Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }
}
