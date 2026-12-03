using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

/// <summary>
/// Categorization of live input signal level for calibration and UI diagnostics.
/// </summary>
public enum SignalLevelStatus
{
    Silent = 0,
    TooQuiet = 1,
    Normal = 2,
    Clipping = 3
}

/// <summary>
/// Allocation-free analyzer for RMS/peak amplitude, dBFS conversion, and clipping detection.
/// </summary>
public sealed class SignalLevelAnalyzer
{
    public const float SilenceFloorDb = -120f;
    public const float DefaultClippingThresholdLinear = 0.99f;

    private readonly float _clippingThresholdLinear;

    public SignalLevelAnalyzer(float clippingThresholdLinear = DefaultClippingThresholdLinear)
    {
        if (clippingThresholdLinear <= 0f || clippingThresholdLinear > 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(clippingThresholdLinear));
        }

        _clippingThresholdLinear = clippingThresholdLinear;
    }

    public SignalLevelMetrics Analyze(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return SignalLevelMetrics.Silence;
        }

        double sumSquares = 0.0;
        float peak = 0f;

        for (int i = 0; i < samples.Length; i++)
        {
            float sample = samples[i];
            float abs = MathF.Abs(sample);
            if (abs > peak)
            {
                peak = abs;
            }

            sumSquares += (double)sample * sample;
        }

        float rms = (float)Math.Sqrt(sumSquares / samples.Length);
        float rmsDb = LinearToDb(rms);
        float peakDb = LinearToDb(peak);
        bool clipping = peak >= _clippingThresholdLinear;

        return new SignalLevelMetrics(rmsDb, peakDb, clipping, rms, peak);
    }

    public static float LinearToDb(float linearAmplitude)
    {
        if (linearAmplitude <= 1e-6f)
        {
            return SilenceFloorDb;
        }

        float db = 20f * MathF.Log10(linearAmplitude);
        return Math.Max(db, SilenceFloorDb);
    }

    public static float DbToLinear(float db)
    {
        if (db <= SilenceFloorDb)
        {
            return 0f;
        }

        return MathF.Pow(10f, db / 20f);
    }

    public static SignalLevelStatus Classify(
        SignalLevelMetrics metrics,
        float noiseGateDb = -55f,
        float minOptimalRmsDb = -42f)
    {
        if (metrics.Clipping)
        {
            return SignalLevelStatus.Clipping;
        }

        if (metrics.RmsDb <= noiseGateDb)
        {
            return SignalLevelStatus.Silent;
        }

        if (metrics.RmsDb < minOptimalRmsDb)
        {
            return SignalLevelStatus.TooQuiet;
        }

        return SignalLevelStatus.Normal;
    }
}
