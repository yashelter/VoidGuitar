namespace VoidGuitar.Audio;

/// <summary>
/// Built-in catalog of polyphonic <see cref="ChordRecognitionTarget"/> templates for standard guitar chords.
/// Pitch classes: C=0, C#=1, D=2, D#=3, E=4, F=5, F#=6, G=7, G#=8, A=9, A#=10, B=11.
/// </summary>
public static class ChordRecognitionCatalog
{
    private const double E2 = 82.4068892282175;
    private const double A2 = 110.0;

    private static readonly Dictionary<string, ChordRecognitionTarget> Targets =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["C"] = ChordRecognitionTarget.FromPitchClasses("C", 0, 0, [0, 4, 7], [4], [3], [E2]),
            ["D"] = ChordRecognitionTarget.FromPitchClasses("D", 2, 2, [2, 6, 9], [6], [5], [E2, A2]),
            ["Dm"] = ChordRecognitionTarget.FromPitchClasses("Dm", 2, 2, [2, 5, 9], [5], [6], [E2, A2]),
            ["E"] = ChordRecognitionTarget.FromPitchClasses("E", 4, 4, [4, 8, 11], [8], [7]),
            ["Em"] = ChordRecognitionTarget.FromPitchClasses("Em", 4, 4, [4, 7, 11], [7], [8]),
            ["F"] = ChordRecognitionTarget.FromPitchClasses("F", 5, 5, [5, 9, 0], [9], [8]),
            ["G"] = ChordRecognitionTarget.FromPitchClasses("G", 7, 7, [7, 11, 2], [11], [10, 5]),
            ["A"] = ChordRecognitionTarget.FromPitchClasses("A", 9, 9, [9, 1, 4], [1], [0], [E2]),
            ["Am"] = ChordRecognitionTarget.FromPitchClasses("Am", 9, 9, [9, 0, 4], [0], [1], [E2]),
            ["Bm"] = ChordRecognitionTarget.FromPitchClasses("Bm", 11, 11, [11, 2, 6], [2], [3], [E2]),
            ["A7"] = ChordRecognitionTarget.FromPitchClasses("A7", 9, 9, [9, 1, 4, 7], [1, 7], [0], [E2]),
            ["B7"] = ChordRecognitionTarget.FromPitchClasses("B7", 11, 11, [11, 3, 6, 9], [3, 9], [2], [E2]),
            ["C7"] = ChordRecognitionTarget.FromPitchClasses("C7", 0, 0, [0, 4, 7, 10], [4, 10], [3, 11], [E2]),
            ["D7"] = ChordRecognitionTarget.FromPitchClasses("D7", 2, 2, [2, 6, 9, 0], [6, 0], [5], [E2, A2]),
            ["E7"] = ChordRecognitionTarget.FromPitchClasses("E7", 4, 4, [4, 8, 11, 2], [8, 2], [7]),
            ["G7"] = ChordRecognitionTarget.FromPitchClasses("G7", 7, 7, [7, 11, 2, 5], [11, 5], [10]),
            ["Am7"] = ChordRecognitionTarget.FromPitchClasses("Am7", 9, 9, [9, 0, 4, 7], [0, 7], [1], [E2]),
            ["Dm7"] = ChordRecognitionTarget.FromPitchClasses("Dm7", 2, 2, [2, 5, 9, 0], [5, 0], [6], [E2, A2]),
            ["Em7"] = ChordRecognitionTarget.FromPitchClasses("Em7", 4, 4, [4, 7, 11, 2], [7, 2], [8]),
            ["Cmaj7"] = ChordRecognitionTarget.FromPitchClasses("Cmaj7", 0, 0, [0, 4, 7, 11], [4, 11], [3, 10], [E2]),
            ["Fmaj7"] = ChordRecognitionTarget.FromPitchClasses("Fmaj7", 5, 5, [5, 9, 0, 4], [9, 4], [8], [E2, A2])
        };

    public static IReadOnlyCollection<ChordRecognitionTarget> All => Targets.Values;

    public static ChordRecognitionTarget Get(string chordName)
    {
        if (!Targets.TryGetValue(chordName, out ChordRecognitionTarget? target))
        {
            throw new KeyNotFoundException($"Unknown chord target '{chordName}'.");
        }

        return target;
    }

    public static bool TryGet(string chordName, out ChordRecognitionTarget? target)
        => Targets.TryGetValue(chordName, out target);
}
