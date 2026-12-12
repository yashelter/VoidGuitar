using VoidGuitar.Core.Catalogs;

namespace VoidGuitar.Audio;

/// <summary>
/// Standard 6-string guitar chord fret voicings (low E2 to high E4; -1 indicates muted string).
/// </summary>
public static class GuitarChordPresets
{
    private static readonly Dictionary<string, int[]> StandardVoicings =
        DefaultChordCatalog.All.ToDictionary(c => c.Symbol,
            c => c.PrimaryShape!.Positions.OrderByDescending(p => p.StringNumber).Select(p => p.Fret).ToArray(),
            StringComparer.OrdinalIgnoreCase);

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
