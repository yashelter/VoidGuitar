using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

/// <summary>
/// Calibrates ambient room/interface noise floor and provides an adaptive noise gate.
/// All runtime gate checks are allocation-free.
/// </summary>
public sealed class NoiseFloorCalibrator
{
    private readonly SignalLevelAnalyzer _levelAnalyzer = new();
    private float _marginDb;
    private readonly float _minGateDb;
    private readonly float _maxGateDb;

    private double _calibrationSumSquares;
    private long _calibrationSampleCount;
    private long _calibrationTargetSamples;
    private float _calibrationMaxRmsDb = SignalLevelAnalyzer.SilenceFloorDb;

    public NoiseFloorCalibrator(
        float marginDb = 8.0f,
        float minGateDb = -75.0f,
        float maxGateDb = -18.0f,
        float initialGateDb = -55.0f)
    {
        _marginDb = marginDb;
        _minGateDb = minGateDb;
        _maxGateDb = maxGateDb;
        NoiseGateDb = Math.Clamp(initialGateDb, _minGateDb, _maxGateDb);
        NoiseFloorDb = NoiseGateDb - _marginDb;
    }

    public bool IsCalibrating { get; private set; }
    public float NoiseFloorDb { get; private set; }
    public float NoiseGateDb { get; private set; }
    public float MarginDb => _marginDb;

    public double CalibrationProgress =>
        !IsCalibrating || _calibrationTargetSamples <= 0
            ? (IsCalibrating ? 0.0 : 1.0)
            : Math.Clamp((double)_calibrationSampleCount / _calibrationTargetSamples, 0.0, 1.0);

    public void BeginCalibration(double durationSeconds = 3.0, int sampleRate = 48000)
    {
        if (durationSeconds <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        }

        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        _calibrationSumSquares = 0.0;
        _calibrationSampleCount = 0;
        _calibrationTargetSamples = Math.Max(1, (long)Math.Round(durationSeconds * sampleRate));
        _calibrationMaxRmsDb = SignalLevelAnalyzer.SilenceFloorDb;
        IsCalibrating = true;
    }

    /// <summary>
    /// Feeds a silent ambient frame during calibration. Returns true when calibration completes.
    /// </summary>
    public bool ProcessCalibrationFrame(ReadOnlySpan<float> samples)
    {
        if (!IsCalibrating || samples.IsEmpty)
        {
            return false;
        }

        SignalLevelMetrics metrics = _levelAnalyzer.Analyze(samples);
        _calibrationSumSquares += (double)metrics.RmsLinear * metrics.RmsLinear * samples.Length;
        _calibrationSampleCount += samples.Length;
        if (metrics.RmsDb > _calibrationMaxRmsDb)
        {
            _calibrationMaxRmsDb = metrics.RmsDb;
        }

        if (_calibrationSampleCount >= _calibrationTargetSamples)
        {
            CompleteCalibration();
            return true;
        }

        return false;
    }

    public void CompleteCalibration()
    {
        if (_calibrationSampleCount > 0)
        {
            float meanRms = (float)Math.Sqrt(_calibrationSumSquares / _calibrationSampleCount);
            float meanDb = SignalLevelAnalyzer.LinearToDb(meanRms);
            // Blend mean noise floor with peak ambient frame to avoid transient micro-triggers.
            NoiseFloorDb = Math.Max(meanDb, (_calibrationMaxRmsDb + meanDb) * 0.5f);
            NoiseGateDb = Math.Clamp(NoiseFloorDb + _marginDb, _minGateDb, _maxGateDb);
        }

        IsCalibrating = false;
    }

    public void SetManualGateDb(float gateDb)
    {
        NoiseGateDb = Math.Clamp(gateDb, _minGateDb, _maxGateDb);
    }

    public void ApplyManualCalibration(float noiseFloorDb, float marginDb)
    {
        _marginDb = Math.Clamp(marginDb, 0f, 30f);
        NoiseFloorDb = Math.Clamp(noiseFloorDb, _minGateDb - _marginDb, _maxGateDb);
        NoiseGateDb = Math.Clamp(NoiseFloorDb + _marginDb, _minGateDb, _maxGateDb);
        IsCalibrating = false;
    }

    /// <summary>
    /// Slowly adapts noise floor upward or downward when observing idle background levels.
    /// </summary>
    public void UpdateAdaptiveIdle(SignalLevelMetrics metrics, float smoothing = 0.05f)
    {
        if (IsCalibrating)
        {
            return;
        }

        if (metrics.RmsDb < NoiseGateDb)
        {
            float alpha = Math.Clamp(smoothing, 0.001f, 0.5f);
            NoiseFloorDb = NoiseFloorDb * (1f - alpha) + metrics.RmsDb * alpha;
            NoiseGateDb = Math.Clamp(NoiseFloorDb + _marginDb, _minGateDb, _maxGateDb);
        }
    }

    public bool IsAboveGate(SignalLevelMetrics metrics) => metrics.RmsDb >= NoiseGateDb;

    public bool IsAboveGate(ReadOnlySpan<float> samples)
    {
        SignalLevelMetrics metrics = _levelAnalyzer.Analyze(samples);
        return metrics.RmsDb >= NoiseGateDb;
    }

    /// <summary>
    /// Zeroes out <paramref name="samples"/> if its RMS falls below <see cref="NoiseGateDb"/>.
    /// </summary>
    public bool ApplyNoiseGate(Span<float> samples)
    {
        if (IsAboveGate(samples))
        {
            return true;
        }

        samples.Clear();
        return false;
    }
}
