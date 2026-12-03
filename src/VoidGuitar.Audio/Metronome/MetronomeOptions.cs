namespace VoidGuitar.Audio;

/// <summary>
/// Configuration for gradual automatic BPM stepping inside <see cref="MetronomeEngine"/>.
/// Supports both accelerating (StartBpm &lt; TargetBpm) and decelerating (StartBpm &gt; TargetBpm).
/// </summary>
public sealed record SpeedTrainerOptions
{
    public static SpeedTrainerOptions Disabled { get; } = new() { Enabled = false };

    public bool Enabled { get; init; }
    public double StartBpm { get; init; } = 70.0;
    public double TargetBpm { get; init; } = 120.0;
    public double BpmStep { get; init; } = 5.0;
    public int BarsPerStep { get; init; } = 4;
}

/// <summary>
/// Configuration for periodic muted bars to practice internal rhythm consistency.
/// </summary>
public sealed record MutedBarsOptions
{
    public static MutedBarsOptions Disabled { get; } = new() { Enabled = false };

    public bool Enabled { get; init; }
    public int PlayBars { get; init; } = 3;
    public int MuteBars { get; init; } = 1;
}

/// <summary>
/// Full configuration snapshot for <see cref="MetronomeEngine"/>.
/// </summary>
public sealed record MetronomeOptions
{
    public double Bpm { get; init; } = 100.0;
    public MetronomeTimeSignature TimeSignature { get; init; } = MetronomeTimeSignature.FourFour;
    public MetronomeSubdivision Subdivision { get; init; } = MetronomeSubdivision.Quarter;
    public MetronomeClickSound ClickSound { get; init; } = MetronomeClickSound.Woodblock;
    public bool AccentFirstBeat { get; init; } = true;
    public int CountInBars { get; init; } = 0;
    public float Volume { get; init; } = 0.85f;
    public SpeedTrainerOptions SpeedTrainer { get; init; } = SpeedTrainerOptions.Disabled;
    public MutedBarsOptions MutedBars { get; init; } = MutedBarsOptions.Disabled;
}
