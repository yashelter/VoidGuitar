using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Audio;

/// <summary>
/// Built-in catalog of polyphonic <see cref="ChordRecognitionTarget"/> templates for standard guitar chords.
/// Pitch classes: C=0, C#=1, D=2, D#=3, E=4, F=5, F#=6, G=7, G#=8, A=9, A#=10, B=11.
/// </summary>
public static class ChordRecognitionCatalog
{
    private const int OCTAVE = 12;
    private const int MINOR_THIRD = 3;
    private const int MAJOR_THIRD = 4;
    private const int FIFTH = 7;
    private const int MINOR_SEVENTH = 10;
    private const int MAJOR_SEVENTH = 11;

    private static readonly Dictionary<string, ChordRecognitionTarget> Targets =
        DefaultChordCatalog.All.ToDictionary(c => c.Symbol, c => Create(c, c.PrimaryShape!), StringComparer.OrdinalIgnoreCase);

    public static ChordRecognitionTarget Create(Chord chord, ChordShape shape, Tuning? tuning = null, int capoFret = 0)
    {
        ArgumentNullException.ThrowIfNull(chord);
        ArgumentNullException.ThrowIfNull(shape);
        Tuning active = tuning ?? Tuning.Standard;
        IReadOnlyList<int> notes = shape.GetMidiNotes(active, capoFret);
        StringFretFinger? rootPosition = shape.Positions.FirstOrDefault(p => p.IsRoot && p.IsSounding);
        int root = rootPosition is null
            ? ((int)chord.RootNote + capoFret) % OCTAVE
            : (int)active.GetPitchClass(rootPosition.StringNumber, rootPosition.Fret, capoFret);
        int[] required = notes.Select(n => n % OCTAVE).Distinct().ToArray();
        int fifth = (root + FIFTH) % OCTAVE;
        int[] quality = required.Where(n => n != root && n != fifth).ToArray();
        int[] intervals = [MINOR_THIRD, MAJOR_THIRD, MINOR_SEVENTH, MAJOR_SEVENTH];
        int[] forbidden = intervals.Select(i => (root + i) % OCTAVE).Except(required).ToArray();
        double[] muted = shape.MutedStrings.Select(s => active.GetFrequencyHz(s, 0, capoFret)).ToArray();
        return ChordRecognitionTarget.FromPitchClasses(chord.Symbol, root, notes.Min() % OCTAVE,
            required, quality, forbidden, muted);
    }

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
