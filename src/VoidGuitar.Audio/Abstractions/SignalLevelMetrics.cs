namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Instantaneous signal level measurements in dBFS and linear amplitude.
/// </summary>
public readonly record struct SignalLevelMetrics
{
    public static SignalLevelMetrics Silence => new(-120f, -120f, false, 0f, 0f);

    public SignalLevelMetrics(
        float rmsDb,
        float peakDb,
        bool clipping,
        float rmsLinear = 0f,
        float peakLinear = 0f)
    {
        RmsDb = rmsDb;
        PeakDb = peakDb;
        Clipping = clipping;
        RmsLinear = rmsLinear;
        PeakLinear = peakLinear;
    }

    public float RmsDb { get; init; }
    public float PeakDb { get; init; }
    public bool Clipping { get; init; }
    public float RmsLinear { get; init; }
    public float PeakLinear { get; init; }
}
