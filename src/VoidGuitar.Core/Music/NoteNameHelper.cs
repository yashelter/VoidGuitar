namespace VoidGuitar.Core.Music;

/// <summary>
/// Helper utilities for MIDI notes, frequencies (A4 = 440 Hz), English/Russian note names, and enharmonic parsing.
/// </summary>
public static class NoteNameHelper
{
    private static readonly string[] SharpSymbols =
    [
        "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"
    ];

    private static readonly string[] FlatSymbols =
    [
        "C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"
    ];

    private static readonly string[] SharpRussianNames =
    [
        "До", "До-диез", "Ре", "Ре-диез", "Ми", "Фа",
        "Фа-диез", "Соль", "Соль-диез", "Ля", "Ля-диез", "Си"
    ];

    private static readonly string[] FlatRussianNames =
    [
        "До", "Ре-бемоль", "Ре", "Ми-бемоль", "Ми", "Фа",
        "Соль-бемоль", "Соль", "Ля-бемоль", "Ля", "Си-бемоль", "Си"
    ];

    private static readonly Dictionary<string, PitchClass> NameLookup = new(StringComparer.OrdinalIgnoreCase)
    {
        ["C"] = PitchClass.C, ["До"] = PitchClass.C,
        ["C#"] = PitchClass.CSharp, ["C♯"] = PitchClass.CSharp, ["До-диез"] = PitchClass.CSharp, ["До диез"] = PitchClass.CSharp,
        ["Db"] = PitchClass.CSharp, ["D♭"] = PitchClass.CSharp, ["Ре-бемоль"] = PitchClass.CSharp, ["Ре бемоль"] = PitchClass.CSharp,
        ["D"] = PitchClass.D, ["Ре"] = PitchClass.D,
        ["D#"] = PitchClass.DSharp, ["D♯"] = PitchClass.DSharp, ["Ре-диез"] = PitchClass.DSharp, ["Ре диез"] = PitchClass.DSharp,
        ["Eb"] = PitchClass.DSharp, ["E♭"] = PitchClass.DSharp, ["Ми-бемоль"] = PitchClass.DSharp, ["Ми бемоль"] = PitchClass.DSharp,
        ["E"] = PitchClass.E, ["Ми"] = PitchClass.E,
        ["F"] = PitchClass.F, ["Фа"] = PitchClass.F,
        ["F#"] = PitchClass.FSharp, ["F♯"] = PitchClass.FSharp, ["Фа-диез"] = PitchClass.FSharp, ["Фа диез"] = PitchClass.FSharp,
        ["Gb"] = PitchClass.FSharp, ["G♭"] = PitchClass.FSharp, ["Соль-бемоль"] = PitchClass.FSharp, ["Соль бемоль"] = PitchClass.FSharp,
        ["G"] = PitchClass.G, ["Соль"] = PitchClass.G,
        ["G#"] = PitchClass.GSharp, ["G♯"] = PitchClass.GSharp, ["Соль-диез"] = PitchClass.GSharp, ["Соль диез"] = PitchClass.GSharp,
        ["Ab"] = PitchClass.GSharp, ["A♭"] = PitchClass.GSharp, ["Ля-бемоль"] = PitchClass.GSharp, ["Ля бемоль"] = PitchClass.GSharp,
        ["A"] = PitchClass.A, ["Ля"] = PitchClass.A,
        ["A#"] = PitchClass.ASharp, ["A♯"] = PitchClass.ASharp, ["Ля-диез"] = PitchClass.ASharp, ["Ля диез"] = PitchClass.ASharp,
        ["Bb"] = PitchClass.ASharp, ["B♭"] = PitchClass.ASharp, ["Си-бемоль"] = PitchClass.ASharp, ["Си бемоль"] = PitchClass.ASharp,
        ["H"] = PitchClass.B, ["B"] = PitchClass.B, ["Си"] = PitchClass.B
    };

    /// <summary>
    /// Converts a MIDI note number (0..127) to its pitch class.
    /// </summary>
    public static PitchClass MidiToPitchClass(int midiNote)
    {
        var mod = ((midiNote % 12) + 12) % 12;
        return (PitchClass)mod;
    }

    /// <summary>
    /// Returns the scientific octave number of a MIDI note (MIDI 60 = C4 -> octave 4).
    /// </summary>
    public static int MidiToOctave(int midiNote) => (midiNote / 12) - 1;

    /// <summary>
    /// Converts a MIDI note number to frequency in Hz using 12-TET with A4 = 440.0 Hz.
    /// </summary>
    public static double MidiToFrequencyHz(double midiNote) =>
        440.0 * Math.Pow(2.0, (midiNote - 69.0) / 12.0);

    /// <summary>
    /// Converts a frequency in Hz to the nearest fractional MIDI note number.
    /// </summary>
    public static double FrequencyHzToMidi(double frequencyHz)
    {
        if (frequencyHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frequencyHz), "Frequency must be positive.");
        }

        return 69.0 + (12.0 * Math.Log2(frequencyHz / 440.0));
    }

    /// <summary>
    /// Formats a MIDI note with scientific octave, e.g. "E2", "A4".
    /// </summary>
    public static string FormatMidiNote(int midiNote, bool preferFlats = false) =>
        $"{ToSymbol(MidiToPitchClass(midiNote), preferFlats)}{MidiToOctave(midiNote)}";

    /// <summary>
    /// Returns the English symbol for a pitch class (e.g., "C#", "Bb").
    /// </summary>
    public static string ToSymbol(PitchClass pitchClass, bool preferFlats = false) =>
        preferFlats ? FlatSymbols[(int)pitchClass] : SharpSymbols[(int)pitchClass];

    /// <summary>
    /// Returns the Russian solfege name for a pitch class (e.g., "До-диез", "Си-бемоль").
    /// </summary>
    public static string ToRussianName(PitchClass pitchClass, bool preferFlats = false) =>
        preferFlats ? FlatRussianNames[(int)pitchClass] : SharpRussianNames[(int)pitchClass];

    /// <summary>
    /// Parses an English or Russian note name (with optional trailing octave digit) into a pitch class.
    /// </summary>
    public static bool TryParsePitchClass(string? input, out PitchClass pitchClass)
    {
        pitchClass = default;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmed = input.Trim();
        if (NameLookup.TryGetValue(trimmed, out pitchClass))
        {
            return true;
        }

        // Strip trailing octave digits (e.g., "E2", "F#4", "Bb3")
        var end = trimmed.Length;
        while (end > 0 && (char.IsDigit(trimmed[end - 1]) || trimmed[end - 1] == '-'))
        {
            end--;
        }

        if (end > 0 && end < trimmed.Length)
        {
            var withoutOctave = trimmed[..end].Trim();
            return NameLookup.TryGetValue(withoutOctave, out pitchClass);
        }

        return false;
    }

    /// <summary>
    /// Computes signed cents difference between a measured frequency and target MIDI note.
    /// </summary>
    public static double CalculateCentsOffset(double measuredFrequencyHz, int targetMidiNote)
    {
        var targetHz = MidiToFrequencyHz(targetMidiNote);
        return 1200.0 * Math.Log2(measuredFrequencyHz / targetHz);
    }
}
