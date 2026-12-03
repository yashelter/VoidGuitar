namespace VoidGuitar.Audio;

/// <summary>
/// Supported metronome time signatures (2/4, 3/4, 4/4, 5/4, 6/8, 7/8, or custom).
/// </summary>
public readonly record struct MetronomeTimeSignature
{
    public static MetronomeTimeSignature TwoFour { get; } = new(2, 4);
    public static MetronomeTimeSignature ThreeFour { get; } = new(3, 4);
    public static MetronomeTimeSignature FourFour { get; } = new(4, 4);
    public static MetronomeTimeSignature FiveFour { get; } = new(5, 4);
    public static MetronomeTimeSignature SixEight { get; } = new(6, 8);
    public static MetronomeTimeSignature SevenEight { get; } = new(7, 8);

    public MetronomeTimeSignature(int beatsPerBar, int beatUnit)
    {
        if (beatsPerBar is < 1 or > 16)
        {
            throw new ArgumentOutOfRangeException(nameof(beatsPerBar), "BeatsPerBar must be between 1 and 16.");
        }

        if (beatUnit is not (2 or 4 or 8 or 16))
        {
            throw new ArgumentOutOfRangeException(nameof(beatUnit), "BeatUnit must be 2, 4, 8, or 16.");
        }

        BeatsPerBar = beatsPerBar;
        BeatUnit = beatUnit;
    }

    public int BeatsPerBar { get; }
    public int BeatUnit { get; }

    public override string ToString() => $"{BeatsPerBar}/{BeatUnit}";
}
