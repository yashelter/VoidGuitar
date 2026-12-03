namespace VoidGuitar.Core.Music;

/// <summary>
/// Represents an instrument string tuning and provides MIDI/frequency mapping for any string, fret, and capo position.
/// String numbers are 1-based guitar convention: 1 = highest-pitched string (E4), 6 = lowest-pitched string (E2).
/// </summary>
public sealed class Tuning
{
    public string Id { get; set; } = "standard";
    public string Name { get; set; } = "Standard (E A D G B E)";
    public string RussianName { get; set; } = "Стандартный (E–A–D–G–B–E)";

    /// <summary>
    /// Open-string MIDI notes ordered from lowest string (StringCount, e.g. 6 = E2 = 40)
    /// to highest string (1 = E4 = 64).
    /// </summary>
    public List<int> OpenStringMidiNotes { get; set; } = [40, 45, 50, 55, 59, 64];

    public int StringCount => OpenStringMidiNotes.Count;

    public Tuning()
    {
    }

    public Tuning(string id, string name, string russianName, IReadOnlyList<int> openStringMidiNotesFromLowest)
    {
        if (openStringMidiNotesFromLowest is null || openStringMidiNotesFromLowest.Count == 0)
        {
            throw new ArgumentException("Tuning must contain at least one string.", nameof(openStringMidiNotesFromLowest));
        }

        Id = id;
        Name = name;
        RussianName = russianName;
        OpenStringMidiNotes = [.. openStringMidiNotesFromLowest];
    }

    /// <summary>
    /// Gets the open-string MIDI note for a 1-based guitar string number (1 = highest, StringCount = lowest),
    /// shifted up by <paramref name="capoFret"/> semitones.
    /// </summary>
    public int GetOpenMidiNote(int stringNumber, int capoFret = 0)
    {
        ValidateStringAndCapo(stringNumber, capoFret);
        var indexFromLowest = StringCount - stringNumber;
        return OpenStringMidiNotes[indexFromLowest] + capoFret;
    }

    /// <summary>
    /// Gets the MIDI note for a 1-based string number and relative fret (0 = open, >0 = fretted).
    /// </summary>
    public int GetMidiNote(int stringNumber, int fret, int capoFret = 0)
    {
        if (fret < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fret), "Fret must be >= 0 for sounding notes.");
        }

        return GetOpenMidiNote(stringNumber, capoFret) + fret;
    }

    /// <summary>
    /// Gets the fundamental frequency in Hz for a string, fret, and capo position.
    /// </summary>
    public double GetFrequencyHz(int stringNumber, int fret, int capoFret = 0) =>
        NoteNameHelper.MidiToFrequencyHz(GetMidiNote(stringNumber, fret, capoFret));

    /// <summary>
    /// Gets the pitch class for a string, fret, and capo position.
    /// </summary>
    public PitchClass GetPitchClass(int stringNumber, int fret, int capoFret = 0) =>
        NoteNameHelper.MidiToPitchClass(GetMidiNote(stringNumber, fret, capoFret));

    /// <summary>
    /// Gets the formatted note name with octave (e.g., "E2", "F#4").
    /// </summary>
    public string GetNoteLabel(int stringNumber, int fret, int capoFret = 0, bool preferFlats = false) =>
        NoteNameHelper.FormatMidiNote(GetMidiNote(stringNumber, fret, capoFret), preferFlats);

    private void ValidateStringAndCapo(int stringNumber, int capoFret)
    {
        if (stringNumber < 1 || stringNumber > StringCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stringNumber),
                $"String number must be between 1 and {StringCount}, got {stringNumber}.");
        }

        if (capoFret < 0 || capoFret > 12)
        {
            throw new ArgumentOutOfRangeException(
                nameof(capoFret),
                $"Capo fret must be between 0 and 12, got {capoFret}.");
        }
    }

    public static Tuning Standard { get; } = new(
        "standard",
        "Standard (E A D G B E)",
        "Стандартный (E–A–D–G–B–E)",
        [40, 45, 50, 55, 59, 64]);

    public static Tuning DropD { get; } = new(
        "drop-d",
        "Drop D (D A D G B E)",
        "Drop D (D–A–D–G–B–E)",
        [38, 45, 50, 55, 59, 64]);

    public static Tuning HalfStepDown { get; } = new(
        "half-step-down",
        "Half-Step Down (Eb Ab Db Gb Bb Eb)",
        "На полтона ниже (Eb)",
        [39, 44, 49, 54, 58, 63]);

    public static Tuning OpenG { get; } = new(
        "open-g",
        "Open G (D G D G B D)",
        "Открытый Соль (Open G)",
        [38, 43, 50, 55, 59, 62]);

    public static Tuning Dadgad { get; } = new(
        "dadgad",
        "DADGAD (D A D G A D)",
        "DADGAD",
        [38, 45, 50, 55, 57, 62]);

    public static IReadOnlyList<Tuning> AllBuiltIn { get; } =
    [
        Standard,
        DropD,
        HalfStepDown,
        OpenG,
        Dadgad
    ];

    public static Tuning FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return Standard;
        }

        return AllBuiltIn.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? Standard;
    }

    public static Tuning CreateCustom(
        string id,
        string name,
        string russianName,
        IReadOnlyList<int> openStringMidiNotesFromLowest) =>
        new(id, name, russianName, openStringMidiNotesFromLowest);
}
