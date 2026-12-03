namespace VoidGuitar.Audio;

/// <summary>
/// Standard 6-string guitar chord fret voicings (low E2 to high E4; -1 indicates muted string).
/// </summary>
public static class GuitarChordPresets
{
    private static readonly Dictionary<string, int[]> StandardVoicings =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["C"] = [-1, 3, 2, 0, 1, 0],
            ["D"] = [-1, -1, 0, 2, 3, 2],
            ["Dm"] = [-1, -1, 0, 2, 3, 1],
            ["E"] = [0, 2, 2, 1, 0, 0],
            ["Em"] = [0, 2, 2, 0, 0, 0],
            ["F"] = [1, 3, 3, 2, 1, 1],
            ["G"] = [3, 2, 0, 0, 0, 3],
            ["A"] = [-1, 0, 2, 2, 2, 0],
            ["Am"] = [-1, 0, 2, 2, 1, 0],
            ["Bm"] = [-1, 2, 4, 4, 3, 2],
            ["A7"] = [-1, 0, 2, 0, 2, 0],
            ["B7"] = [-1, 2, 1, 2, 0, 2],
            ["C7"] = [-1, 3, 2, 3, 1, 0],
            ["D7"] = [-1, -1, 0, 2, 1, 2],
            ["E7"] = [0, 2, 0, 1, 0, 0],
            ["G7"] = [3, 2, 0, 0, 0, 1],
            ["Am7"] = [-1, 0, 2, 0, 1, 0],
            ["Dm7"] = [-1, -1, 0, 2, 1, 1],
            ["Em7"] = [0, 2, 2, 0, 3, 0],
            ["Cmaj7"] = [-1, 3, 2, 0, 0, 0],
            ["Fmaj7"] = [-1, -1, 3, 2, 1, 0]
        };

    public static IReadOnlyCollection<string> Names => StandardVoicings.Keys;

    public static ReadOnlySpan<int> GetFrets(string chordName)
    {
        if (!StandardVoicings.TryGetValue(chordName, out int[]? frets))
        {
            throw new KeyNotFoundException($"Unknown guitar chord preset '{chordName}'.");
        }

        return frets;
    }

    public static bool TryGetFrets(string chordName, out ReadOnlySpan<int> frets)
    {
        if (StandardVoicings.TryGetValue(chordName, out int[]? arr))
        {
            frets = arr;
            return true;
        }

        frets = default;
        return false;
    }
}
