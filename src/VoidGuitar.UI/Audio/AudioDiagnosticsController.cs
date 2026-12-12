using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.UI.Audio;

public sealed record AudioDiagnosticsSnapshot(
    SignalLevelMetrics Level,
    PitchDetectionResult Pitch,
    ChordRecognitionResult Chord,
    float[] ChromaBins,
    double ProcessingLatencyMs,
    bool IsNewOnset,
    bool SuppressedByBlanking,
    float NoiseFloorDb,
    float NoiseGateDb,
    bool IsCalibrating,
    double CalibrationProgress,
    string SourceLabel);

/// <summary>
/// Stage 0 (T0.7) UI diagnostics bridge connecting <see cref="IAudioInputService"/>
/// and <see cref="SimulatedAudioInputService"/> to the DSP pipeline
/// (<see cref="SignalLevelAnalyzer"/>, <see cref="NoiseFloorCalibrator"/>,
/// <see cref="SpectralFluxOnsetDetector"/>, <see cref="YinPitchDetector"/>,
/// <see cref="ChromaFeatureExtractor"/>, and <see cref="ChordRecognitionEngine"/>).
/// </summary>
public sealed class AudioDiagnosticsController : IAsyncDisposable
{
    private const int AnalysisWindowSize = 8192;

    private readonly IAudioInputService? _externalInput;
    private readonly SimulatedAudioInputService _simulator;
    private readonly GuitarSignalSynthesizer _synthesizer = new();
    private readonly SignalLevelAnalyzer _levelAnalyzer = new();
    private readonly NoiseFloorCalibrator _calibrator = new();
    private readonly SpectralFluxOnsetDetector _onsetDetector;
    private readonly YinPitchDetector _pitchDetector = new();
    private readonly ChromaFeatureExtractor _chromaExtractor = new(AnalysisWindowSize);
    private readonly ChordRecognitionEngine _chordEngine;
    private readonly float[] _ringBuffer = new float[AnalysisWindowSize];
    private readonly float[] _linearBuffer = new float[AnalysisWindowSize];
    private readonly object _sync = new();

    private int _ringWriteIndex;
    private int _samplesFilled;
    private long _lastDspRunTimestamp;
    private bool _subscribedExternal;
    private string _activeSourceMode = "simulated";
    private string _sourceLabel = "Симулятор гитары";
    private string _targetChordName = "Am";
    private ChordVerificationMode _verificationMode = ChordVerificationMode.Fast;

    public AudioDiagnosticsController(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _externalInput = services.GetService<AudioInputCoordinator>()?.CreateChannel() ?? services.GetService<IAudioInputService>();
        var metronome = services.GetService<MetronomeUiController>();

        _simulator = new SimulatedAudioInputService(new SimulatedAudioInputOptions
        {
            DefaultSampleRate = 48000,
            FrameSize = 4096,
            RealTimePacing = false
        });

        _onsetDetector = new SpectralFluxOnsetDetector(
            fftSize: 1024,
            hopSize: 512,
            noiseGate: _calibrator,
            blankingWindow: metronome?.BlankingWindow);

        _chordEngine = new ChordRecognitionEngine(
            fftSize: AnalysisWindowSize,
            noiseGate: _calibrator,
            blankingWindow: metronome?.BlankingWindow);

        _simulator.AudioFrameReceived += HandleSimulatorFrame;

        Snapshot = CreateEmptySnapshot();
    }

    public bool HasExternalAudioInput => _externalInput is not null;
    public AudioInputStatus ExternalStatus => _externalInput?.Status ?? AudioInputStatus.Stopped;
    public string ActiveSourceMode => _activeSourceMode;
    public string TargetChordName => _targetChordName;
    public ChordVerificationMode VerificationMode => _verificationMode;
    public IReadOnlyList<AudioDeviceInfo> AvailableDevices { get; private set; } = [];
    public string? SelectedExternalDeviceId => _externalInput?.SelectedDevice?.Id;
    public string? LastError { get; private set; }
    public AudioDiagnosticsSnapshot Snapshot { get; private set; }

    public event Action? StateChanged;

    public async Task RefreshDevicesAsync(CancellationToken cancellationToken = default)
    {
        if (_externalInput is null)
        {
            AvailableDevices = await _simulator.GetInputDevicesAsync(cancellationToken);
            return;
        }

        try
        {
            AvailableDevices = await _externalInput.GetInputDevicesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            AvailableDevices = [];
        }

        StateChanged?.Invoke();
    }

    public async Task SelectExternalDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        LastError = null;
        if (_externalInput is null)
        {
            return;
        }

        try
        {
            await _externalInput.SelectDeviceAsync(deviceId, cancellationToken);
            _activeSourceMode = "live";
            _sourceLabel = _externalInput.SelectedDevice?.Name ?? "Аудиовход";
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }

        StateChanged?.Invoke();
    }

    public async Task StartLiveInputAsync(CancellationToken cancellationToken = default)
    {
        LastError = null;
        if (_externalInput is null)
        {
            _activeSourceMode = "simulated";
            _sourceLabel = "Симулятор гитары (IAudioInputService не зарегистрирован)";
            StateChanged?.Invoke();
            return;
        }

        try
        {
            if (!_subscribedExternal)
            {
                _externalInput.AudioFrameReceived += HandleExternalFrame;
                _externalInput.StatusChanged += HandleExternalStatusChanged;
                _subscribedExternal = true;
            }

            _activeSourceMode = "live";
            _sourceLabel = _externalInput.SelectedDevice?.Name ?? "Живой аудиовход";
            await _externalInput.StartAsync(48000, cancellationToken);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }

        StateChanged?.Invoke();
    }

    public async Task StopLiveInputAsync(CancellationToken cancellationToken = default)
    {
        if (_externalInput is not null && _subscribedExternal)
        {
            _externalInput.AudioFrameReceived -= HandleExternalFrame;
            _externalInput.StatusChanged -= HandleExternalStatusChanged;
            _subscribedExternal = false;
            await _externalInput.StopAsync(cancellationToken);
        }

        _activeSourceMode = "simulated";
        _sourceLabel = "Симулятор гитары";
        StateChanged?.Invoke();
    }

    public void SetTargetChord(string chordName, ChordVerificationMode? mode = null)
    {
        if (!string.IsNullOrWhiteSpace(chordName) && ChordRecognitionCatalog.TryGet(chordName, out _))
        {
            _targetChordName = chordName;
        }

        if (mode.HasValue)
        {
            _verificationMode = mode.Value;
        }

        _chordEngine.ResetSustainGuard();
        ReevaluateCurrentWindow();
        StateChanged?.Invoke();
    }

    public void SetVerificationMode(ChordVerificationMode mode)
    {
        _verificationMode = mode;
        _chordEngine.ResetSustainGuard();
        ReevaluateCurrentWindow();
        StateChanged?.Invoke();
    }

    public void BeginNoiseFloorCalibration(double durationSeconds = 3.0)
    {
        _calibrator.BeginCalibration(durationSeconds, 48000);

        // When no live input is actively streaming, calibrate deterministically over simulated room noise.
        if (_externalInput is null || _externalInput.Status != AudioInputStatus.Running)
        {
            var roomNoise = _synthesizer.SynthesizeFrequencies(
                ReadOnlySpan<double>.Empty,
                durationSeconds,
                amplitude: 0.0,
                new GuitarSynthOptions
                {
                    SampleRate = 48000,
                    NoiseLevel = 0.0025f,
                    UseGaussianNoise = true,
                    Seed = 99
                });

            _calibrator.ProcessCalibrationFrame(roomNoise);
            ApplyGateToDetectors();
        }

        Snapshot = Snapshot with
        {
            NoiseFloorDb = _calibrator.NoiseFloorDb,
            NoiseGateDb = _calibrator.NoiseGateDb,
            IsCalibrating = _calibrator.IsCalibrating,
            CalibrationProgress = _calibrator.CalibrationProgress
        };
        StateChanged?.Invoke();
    }

    public async Task InjectSimulatedNoteAsync(string label, double frequencyHz, float noiseLevel = 0.004f)
    {
        LastError = null;
        _activeSourceMode = "simulated";
        _sourceLabel = $"Симуляция ноты: {label} ({frequencyHz:F2} Hz)";

        var samples = _synthesizer.SynthesizeNote(
            frequencyHz,
            durationSeconds: 16384.0 / 48000.0,
            amplitude: 0.78,
            new GuitarSynthOptions
            {
                SampleRate = 48000,
                NoiseLevel = noiseLevel,
                Seed = 101
            });

        await RunThroughSimulatorAsync(samples);
    }

    public async Task InjectSimulatedChordAsync(
        string chordName,
        float noiseLevel = 0.006f,
        double amplitude = 0.80,
        string? customLabel = null)
    {
        LastError = null;
        _activeSourceMode = "simulated";
        _sourceLabel = customLabel ?? $"Симуляция аккорда: {chordName}";

        var samples = _synthesizer.SynthesizeChord(
            chordName,
            durationSeconds: 16384.0 / 48000.0,
            amplitude: amplitude,
            new GuitarSynthOptions
            {
                SampleRate = 48000,
                NoiseLevel = noiseLevel,
                Seed = 202
            });

        await RunThroughSimulatorAsync(samples);
    }

    public async Task InjectSimulatedNoiseAsync()
    {
        LastError = null;
        _activeSourceMode = "simulated";
        _sourceLabel = "Симуляция слабого/зашумлённого сигнала";

        var samples = _synthesizer.SynthesizeChord(
            _targetChordName,
            durationSeconds: 16384.0 / 48000.0,
            amplitude: 0.04,
            new GuitarSynthOptions
            {
                SampleRate = 48000,
                NoiseLevel = 0.18f,
                Seed = 303
            });

        await RunThroughSimulatorAsync(samples);
    }

    private async Task RunThroughSimulatorAsync(float[] samples)
    {
        ResetPipelineBuffers();
        if (_simulator.Status != AudioInputStatus.Running)
        {
            await _simulator.StartAsync(48000);
        }

        _simulator.ResetQueue();
        _simulator.EnqueueSamples(samples);
        _simulator.PumpAvailableFrames(4096, flushPartialWithZeroPadding: false);
    }

    private void HandleSimulatorFrame(AudioFrame frame) =>
        ProcessIncomingFrame(frame, throttleUi: false);

    private void HandleExternalFrame(AudioFrame frame) =>
        ProcessIncomingFrame(frame, throttleUi: true);

    private void HandleExternalStatusChanged(AudioInputStatus status)
    {
        StateChanged?.Invoke();
    }

    private void ProcessIncomingFrame(AudioFrame frame, bool throttleUi)
    {
        if (frame.Samples.IsEmpty || frame.SampleRate <= 0)
        {
            return;
        }

        var span = frame.Samples.Span;
        var level = _levelAnalyzer.Analyze(span);
        var onset = _onsetDetector.ProcessFrame(span, frame.SampleRate, frame.SamplePosition);

        if (_calibrator.IsCalibrating)
        {
            if (_calibrator.ProcessCalibrationFrame(span))
            {
                ApplyGateToDetectors();
            }
        }

        lock (_sync)
        {
            for (var i = 0; i < span.Length; i++)
            {
                _ringBuffer[_ringWriteIndex] = span[i];
                _ringWriteIndex = (_ringWriteIndex + 1) % _ringBuffer.Length;
                if (_samplesFilled < _ringBuffer.Length)
                {
                    _samplesFilled++;
                }
            }

            if (_samplesFilled < 4096)
            {
                return;
            }

            if (throttleUi)
            {
                var elapsedMs = Stopwatch.GetElapsedTime(_lastDspRunTimestamp).TotalMilliseconds;
                if (_lastDspRunTimestamp != 0 && elapsedMs < 55.0)
                {
                    return;
                }
            }

            _lastDspRunTimestamp = Stopwatch.GetTimestamp();

            var tailCount = _ringBuffer.Length - _ringWriteIndex;
            _ringBuffer.AsSpan(_ringWriteIndex, tailCount).CopyTo(_linearBuffer.AsSpan(0, tailCount));
            if (_ringWriteIndex > 0)
            {
                _ringBuffer.AsSpan(0, _ringWriteIndex).CopyTo(_linearBuffer.AsSpan(tailCount, _ringWriteIndex));
            }
        }

        EvaluateLinearBuffer(frame.SampleRate, level, onset.IsOnset, onset.SuppressedByBlanking);
        StateChanged?.Invoke();
    }

    private void ReevaluateCurrentWindow()
    {
        lock (_sync)
        {
            if (_samplesFilled < 4096)
            {
                return;
            }
        }

        var level = _levelAnalyzer.Analyze(_linearBuffer);
        EvaluateLinearBuffer(48000, level, isNewOnset: false, suppressedByBlanking: false);
    }

    private void EvaluateLinearBuffer(
        int sampleRate,
        SignalLevelMetrics level,
        bool isNewOnset,
        bool suppressedByBlanking)
    {
        var swStart = Stopwatch.GetTimestamp();
        var windowSpan = _linearBuffer.AsSpan(0, AnalysisWindowSize);
        var pitch = _pitchDetector.Detect(windowSpan[^4096..], sampleRate);

        var chromaBins = new float[12];
        _chromaExtractor.NoiseGateDb = _calibrator.NoiseGateDb;
        _chromaExtractor.Extract(windowSpan, sampleRate, chromaBins);

        var target = ChordRecognitionCatalog.TryGet(_targetChordName, out var foundTarget) && foundTarget is not null
            ? foundTarget
            : ChordRecognitionCatalog.Get("Am");
        var chord = _chordEngine.EvaluateWindow(windowSpan, sampleRate, target, _verificationMode);
        var latencyMs = Stopwatch.GetElapsedTime(swStart).TotalMilliseconds;

        Snapshot = new AudioDiagnosticsSnapshot(
            level,
            pitch,
            chord,
            chromaBins,
            latencyMs,
            isNewOnset,
            suppressedByBlanking,
            _calibrator.NoiseFloorDb,
            _calibrator.NoiseGateDb,
            _calibrator.IsCalibrating,
            _calibrator.CalibrationProgress,
            _sourceLabel);
    }

    private void ApplyGateToDetectors()
    {
        _pitchDetector.NoiseGateDb = _calibrator.NoiseGateDb;
        _chromaExtractor.NoiseGateDb = _calibrator.NoiseGateDb;
        _chordEngine.NoiseGateDb = _calibrator.NoiseGateDb;
    }

    private void ResetPipelineBuffers()
    {
        lock (_sync)
        {
            Array.Clear(_ringBuffer);
            Array.Clear(_linearBuffer);
            _ringWriteIndex = 0;
            _samplesFilled = 0;
        }

        _onsetDetector.Reset();
        _chordEngine.Reset();
    }

    private AudioDiagnosticsSnapshot CreateEmptySnapshot() =>
        new(
            SignalLevelMetrics.Silence,
            PitchDetectionResult.None,
            new ChordRecognitionResult(
                ChordRecognitionStatus.NoSignal,
                _targetChordName,
                null,
                0f,
                0f,
                false,
                false,
                false,
                -1,
                "Ожидание сигнала"),
            new float[12],
            0.0,
            false,
            false,
            _calibrator.NoiseFloorDb,
            _calibrator.NoiseGateDb,
            false,
            1.0,
            _sourceLabel);

    public async ValueTask DisposeAsync()
    {
        _simulator.AudioFrameReceived -= HandleSimulatorFrame;
        await StopLiveInputAsync();
        await _simulator.DisposeAsync();

        if (_externalInput is not null && _subscribedExternal)
        {
            _externalInput.AudioFrameReceived -= HandleExternalFrame;
            _externalInput.StatusChanged -= HandleExternalStatusChanged;
        }
    }
}
