using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Specific playable guitar fingering variant for a <see cref="Chord"/>.
/// </summary>
public sealed class ChordShape
{
    public string Id { get; set; } = string.Empty;
    public string ChordId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int VariantIndex { get; set; } = 1;
    public int StartingFret { get; set; } = 1;
    public bool IsBarre { get; set; }
    public int Difficulty { get; set; } = 1;
    public List<StringFretFinger> Positions { get; set; } = [];
    public List<BarreDefinition> Barres { get; set; } = [];

    /// <summary>
    /// Muted string numbers (ordered 6 down to 1).
    /// </summary>
    public IReadOnlyList<int> MutedStrings =>
        Positions.Where(p => p.IsMuted).Select(p => p.StringNumber).OrderByDescending(s => s).ToList();

    /// <summary>
    /// Open sounding string numbers (ordered 6 down to 1).
    /// </summary>
    public IReadOnlyList<int> OpenStrings =>
        Positions.Where(p => p.IsOpen).Select(p => p.StringNumber).OrderByDescending(s => s).ToList();

    /// <summary>
    /// All sounding string numbers (open or fretted, ordered 6 down to 1).
    /// </summary>
    public IReadOnlyList<int> SoundingStrings =>
        Positions.Where(p => p.IsSounding).Select(p => p.StringNumber).OrderByDescending(s => s).ToList();

    /// <summary>
    /// Lowest-pitched sounding string number (bass string), or null if no sounding strings exist.
    /// </summary>
    public int? BassString => SoundingStrings.Count > 0 ? SoundingStrings[0] : null;

    /// <summary>
    /// Gets the MIDI notes produced by all sounding strings (ordered low-to-high string number: 6 -> 1).
    /// </summary>
    public IReadOnlyList<int> GetMidiNotes(Tuning? tuning = null, int capoFret = 0)
    {
        var activeTuning = tuning ?? Tuning.Standard;
        return Positions
            .Where(p => p.IsSounding)
            .OrderByDescending(p => p.StringNumber)
            .Select(p => activeTuning.GetMidiNote(p.StringNumber, p.Fret, capoFret))
            .ToList();
    }

    /// <summary>
    /// Gets the frequencies (Hz) produced by all sounding strings (ordered low-to-high: 6 -> 1).
    /// </summary>
    public IReadOnlyList<double> GetFrequenciesHz(Tuning? tuning = null, int capoFret = 0)
    {
        var activeTuning = tuning ?? Tuning.Standard;
        return Positions
            .Where(p => p.IsSounding)
            .OrderByDescending(p => p.StringNumber)
            .Select(p => activeTuning.GetFrequencyHz(p.StringNumber, p.Fret, capoFret))
            .ToList();
    }

    /// <summary>
    /// Gets the pitch classes produced by all sounding strings (ordered low-to-high: 6 -> 1).
    /// </summary>
    public IReadOnlyList<PitchClass> GetPitchClasses(Tuning? tuning = null, int capoFret = 0) =>
        GetMidiNotes(tuning, capoFret)
            .Select(NoteNameHelper.MidiToPitchClass)
            .ToList();

    /// <summary>
    /// Identifies anchor finger positions that stay on the exact same string and fret when transitioning to <paramref name="nextShape"/>.
    /// </summary>
    public IReadOnlyList<StringFretFinger> GetAnchorFingersTo(ChordShape nextShape)
    {
        ArgumentNullException.ThrowIfNull(nextShape);

        return Positions
            .Where(p => p.IsFretted && p.Finger != FingerNumber.None)
            .Where(p => nextShape.Positions.Any(n =>
                n.StringNumber == p.StringNumber &&
                n.Fret == p.Fret &&
                n.Finger == p.Finger))
            .ToList();
    }

    /// <summary>
    /// Identifies guide finger positions where the same finger slides along the same string to a different fret in <paramref name="nextShape"/>.
    /// </summary>
    public IReadOnlyList<StringFretFinger> GetGuideFingersTo(ChordShape nextShape)
    {
        ArgumentNullException.ThrowIfNull(nextShape);

        return Positions
            .Where(p => p.IsFretted && p.Finger != FingerNumber.None)
            .Where(p => nextShape.Positions.Any(n =>
                n.StringNumber == p.StringNumber &&
                n.Fret > 0 &&
                n.Fret != p.Fret &&
                n.Finger == p.Finger))
            .ToList();
    }
}
