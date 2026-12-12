using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Musical chord catalog entry with Russian/English naming, harmonic structure, and fingering shapes.
/// </summary>
public sealed class Chord
{
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public Guid? UserId { get; set; }
    public string Id { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public string RussianName { get; set; } = string.Empty;
    public string EnglishName { get; set; } = string.Empty;
    public ChordType Type { get; set; }
    public PitchClass RootNote { get; set; }
    public List<PitchClass> Notes { get; set; } = [];
    public List<string> IntervalFormula { get; set; } = [];
    public int Difficulty { get; set; } = 1;
    public bool IsCustom { get; set; }
    public int SortOrder { get; set; }
    public List<ChordShape> Shapes { get; set; } = [];

    /// <summary>
    /// Returns the primary (default) shape for this chord, if available.
    /// </summary>
    public ChordShape? PrimaryShape => Shapes.OrderBy(s => s.VariantIndex).FirstOrDefault();

    /// <summary>
    /// Formats note pitch classes for hints/cards (e.g. "A – C – E").
    /// </summary>
    public string FormatNotes(bool preferFlats = false) =>
        string.Join(" – ", Notes.Select(n => NoteNameHelper.ToSymbol(n, preferFlats)));

    /// <summary>
    /// Formats the interval formula (e.g. "1 - b3 - 5").
    /// </summary>
    public string FormatFormula() => string.Join(" - ", IntervalFormula);
}
