using System.Buffers;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

/// <summary>
/// Result of processing an audio block through <see cref="SpectralFluxOnsetDetector"/>.
/// </summary>
public readonly record struct OnsetDetectionResult(
    bool IsOnset,
    bool SuppressedByBlanking,
    float SpectralFlux,
    float AdaptiveThreshold,
    float RmsDb,
    long OnsetSamplePosition);

/// <summary>
/// Zero-allocation spectral flux pluck/strum onset detector with sustain-tail rejection,
/// anti-retrigger cooldown, adaptive noise gate, and metronome blanking support.
/// </summary>
public sealed class SpectralFluxOnsetDetector
{
    private const int FluxHistoryLength = 16;

    private readonly FftProcessor _fft;
    private readonly SignalLevelAnalyzer _levelAnalyzer = new();
    private readonly float[] _ringBuffer;
    private readonly float[] _windowBuffer;
    private readonly float[] _magnitudeBuffer;
    private readonly float[] _prevLogMag;
    private readonly float[] _currLogMag;
    private readonly float[] _fluxHistory = new float[FluxHistoryLength];

    private int _ringWriteIndex;
    private int _samplesSinceLastHop;
    private int _fluxHistoryIndex;
    private int _fluxHistoryCount;
    private long _totalSamplesProcessed;
    private long _lastOnsetSample = long.MinValue / 2;
    private float _prevHopFlux;
    private float _prevHopRms;
    private bool _hasPrevSpectrum;

    public SpectralFluxOnsetDetector(
        int fftSize = 1024,
        int hopSize = 512,
        NoiseFloorCalibrator? noiseGate = null,
        MetronomeBlankingWindow? blankingWindow = null)
    {
        if (hopSize <= 0 || hopSize > fftSize)
        {
            throw new ArgumentOutOfRangeException(nameof(hopSize), "HopSize must be in 1..fftSize.");
        }

        _fft = FftProcessor.GetShared(fftSize);
        HopSize = hopSize;
        NoiseGate = noiseGate;
        BlankingWindow = blankingWindow;

        _ringBuffer = new float[fftSize];
        _windowBuffer = new float[fftSize];
        _magnitudeBuffer = new float[_fft.SpectrumLength];
        _prevLogMag = new float[_fft.SpectrumLength];
        _currLogMag = new float[_fft.SpectrumLength];
    }

    public int FftSize => _fft.FftSize;
    public int HopSize { get; }
    public NoiseFloorCalibrator? NoiseGate { get; set; }
    public MetronomeBlankingWindow? BlankingWindow { get; set; }

    /// <summary>
    /// Fallback RMS dBFS gate when <see cref="NoiseGate"/> is null.
    /// </summary>
    public float FallbackNoiseGateDb { get; set; } = -50f;

    /// <summary>
    /// Cooldown period after an onset during which retriggers are ignored.
    /// Default 140 ms prevents multi-string strum stagger from double-triggering.
    /// </summary>
    public double AntiRetriggerMs { get; set; } = 140.0;

    /// <summary>
    /// Multiplier applied to local rolling flux mean/median for peak picking.
    /// </summary>
    public float SensitivityMultiplier { get; set; } = 2.1f;

    /// <summary>
    /// Additive baseline offset on spectral flux threshold to ignore gentle sustain wobble.
    /// </summary>
    public float MinimumFluxThreshold { get; set; } = 2.2f;

    /// <summary>
    /// Minimum spectral flux required to trigger a re-onset while sustain is already active.
    /// </summary>
    public float SustainReattackMinFlux { get; set; } = 7.0f;

    public void Reset()
    {
        Array.Clear(_ringBuffer);
        Array.Clear(_prevLogMag);
        Array.Clear(_currLogMag);
        Array.Clear(_fluxHistory);
        _ringWriteIndex = 0;
        _samplesSinceLastHop = 0;
        _fluxHistoryIndex = 0;
        _fluxHistoryCount = 0;
        _totalSamplesProcessed = 0;
        _lastOnsetSample = long.MinValue / 2;
        _prevHopFlux = 0f;
        _prevHopRms = 0f;
        _hasPrevSpectrum = false;
    }

    /// <summary>
    /// Processes an incoming audio frame of arbitrary length with zero heap allocations.
    /// </summary>
    public OnsetDetectionResult ProcessFrame(ReadOnlySpan<float> samples, int sampleRate, long frameStartSample = -1)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (samples.IsEmpty)
        {
            return new OnsetDetectionResult(false, false, 0f, MinimumFluxThreshold, SignalLevelAnalyzer.SilenceFloorDb, -1);
        }

        long baseSample = frameStartSample >= 0 ? frameStartSample : _totalSamplesProcessed;
        float gateDb = NoiseGate?.NoiseGateDb ?? FallbackNoiseGateDb;

        bool anyOnset = false;
        bool anyBlanked = false;
        float maxFlux = 0f;
        float lastThreshold = MinimumFluxThreshold;
        float maxRmsDb = SignalLevelAnalyzer.SilenceFloorDb;
        long detectedSamplePos = -1;

        for (int i = 0; i < samples.Length; i++)
        {
            _ringBuffer[_ringWriteIndex] = samples[i];
            _ringWriteIndex = (_ringWriteIndex + 1) % _ringBuffer.Length;
            _samplesSinceLastHop++;
            _totalSamplesProcessed++;

            if (_samplesSinceLastHop >= HopSize)
            {
                _samplesSinceLastHop = 0;
                long hopEndSample = baseSample + i + 1;
                long hopStartSample = hopEndSample - HopSize;

                OnsetDetectionResult hopResult = EvaluateHop(sampleRate, hopStartSample, gateDb, samples.Length - i - 1);
                if (hopResult.SpectralFlux > maxFlux)
                {
                    maxFlux = hopResult.SpectralFlux;
                }

                lastThreshold = hopResult.AdaptiveThreshold;
                if (hopResult.RmsDb > maxRmsDb)
                {
                    maxRmsDb = hopResult.RmsDb;
                }

                if (hopResult.SuppressedByBlanking)
                {
                    anyBlanked = true;
                }

                if (hopResult.IsOnset && !anyOnset)
                {
                    anyOnset = true;
                    detectedSamplePos = hopResult.OnsetSamplePosition;
                }
            }
        }

        return new OnsetDetectionResult(anyOnset, anyBlanked, maxFlux, lastThreshold, maxRmsDb, detectedSamplePos);
    }

    private OnsetDetectionResult EvaluateHop(int sampleRate, long hopStartSample, float gateDb, int remainingSamples)
    {
        float[] window = _windowBuffer;
        float[] magnitudes = _magnitudeBuffer;

        // Linearize circular ring buffer into pre-allocated window array.
        int tailCount = _ringBuffer.Length - _ringWriteIndex;
        _ringBuffer.AsSpan(_ringWriteIndex, tailCount).CopyTo(window.AsSpan(0, tailCount));
        if (_ringWriteIndex > 0)
        {
            _ringBuffer.AsSpan(0, _ringWriteIndex).CopyTo(window.AsSpan(tailCount, _ringWriteIndex));
        }

        Span<float> windowSpan = window.AsSpan(0, _fft.FftSize);
        // Measure RMS on the most recent hop slice so onset energy reflects the fresh transient.
        Span<float> recentHop = windowSpan.Slice(_fft.FftSize - HopSize, HopSize);
        SignalLevelMetrics hopMetrics = _levelAnalyzer.Analyze(recentHop);

        if (hopMetrics.RmsDb < gateDb)
        {
            _hasPrevSpectrum = false;
            _prevHopFlux = 0f;
            _prevHopRms = hopMetrics.RmsLinear;
            PushFluxHistory(0f);
            return new OnsetDetectionResult(false, false, 0f, MinimumFluxThreshold, hopMetrics.RmsDb, -1);
        }

        _fft.ComputeMagnitudeSpectrum(windowSpan, magnitudes.AsSpan(0, _fft.SpectrumLength), applyHannWindow: true);

        int minBin = Math.Max(1, (int)(60.0 * _fft.FftSize / sampleRate));
        int maxBin = Math.Min(_fft.SpectrumLength - 1, (int)(6000.0 * _fft.FftSize / sampleRate));

        float flux = 0f;
        for (int k = minBin; k <= maxBin; k++)
        {
            float logM = MathF.Log(1f + 35f * magnitudes[k]);
            _currLogMag[k] = logM;
            if (_hasPrevSpectrum)
            {
                float diff = logM - _prevLogMag[k];
                if (diff > 0f)
                {
                    // Weight high-frequency attack content slightly more to separate new plucks from sustain tails.
                    float binFreqWeight = k > minBin * 3 ? 1.25f : 1.0f;
                    flux += diff * binFreqWeight;
                }
            }
        }

        // Copy current log magnitudes into _prevLogMag for next hop.
        _currLogMag.AsSpan(minBin, maxBin - minBin + 1).CopyTo(_prevLogMag.AsSpan(minBin, maxBin - minBin + 1));

        if (!_hasPrevSpectrum)
        {
            _hasPrevSpectrum = true;
            // Rising out of silence is itself a strong onset if above gate + slight margin.
            flux = ComputeTotalSpectralEnergy(_currLogMag.AsSpan(minBin, maxBin - minBin + 1));
        }

        float threshold = ComputeAdaptiveThreshold();
        PushFluxHistory(flux);

        bool isBlanked = BlankingWindow is not null && BlankingWindow.IsInputBlanked(hopStartSample, HopSize, sampleRate, remainingSamples);
        long cooldownSamples = (long)Math.Round(AntiRetriggerMs * sampleRate / 1000.0);
        bool inCooldown = (hopStartSample - _lastOnsetSample) < cooldownSamples;

        bool isSustainActive = _prevHopRms >= SignalLevelAnalyzer.DbToLinear(gateDb + 4f);
        bool passesSustainGuard = !isSustainActive
            || (flux >= SustainReattackMinFlux && flux > _prevHopFlux * 1.5f && hopMetrics.RmsLinear > _prevHopRms * 1.06f)
            || (hopMetrics.RmsLinear > _prevHopRms * 1.28f && flux >= threshold);

        bool triggered = !inCooldown && flux >= threshold && passesSustainGuard;
        if (triggered && isBlanked)
        {
            _prevHopFlux = flux;
            _prevHopRms = hopMetrics.RmsLinear;
            return new OnsetDetectionResult(false, true, flux, threshold, hopMetrics.RmsDb, -1);
        }

        if (triggered)
        {
            _lastOnsetSample = hopStartSample;
        }

        _prevHopFlux = flux;
        _prevHopRms = hopMetrics.RmsLinear;

        return new OnsetDetectionResult(
            triggered,
            false,
            flux,
            threshold,
            hopMetrics.RmsDb,
            triggered ? hopStartSample : -1);
    }

    private void PushFluxHistory(float flux)
    {
        _fluxHistory[_fluxHistoryIndex] = flux;
        _fluxHistoryIndex = (_fluxHistoryIndex + 1) % FluxHistoryLength;
        if (_fluxHistoryCount < FluxHistoryLength)
        {
            _fluxHistoryCount++;
        }
    }

    private float ComputeAdaptiveThreshold()
    {
        if (_fluxHistoryCount == 0)
        {
            return MinimumFluxThreshold;
        }

        float sum = 0f;
        for (int i = 0; i < _fluxHistoryCount; i++)
        {
            sum += _fluxHistory[i];
        }

        float mean = sum / _fluxHistoryCount;
        return Math.Max(MinimumFluxThreshold, mean * SensitivityMultiplier + MinimumFluxThreshold * 0.5f);
    }

    private static float ComputeTotalSpectralEnergy(ReadOnlySpan<float> logMag)
    {
        float sum = 0f;
        for (int i = 0; i < logMag.Length; i++)
        {
            sum += logMag[i];
        }

        return sum * 0.65f;
    }
}
