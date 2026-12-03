using System.Globalization;
using VoidGuitar.Core.Music;
using VoidGuitar.Core.Training;

namespace VoidGuitar.UI.Components.Svg;

/// <summary>
/// Controls how much of a chord shape is revealed on <see cref="ChordDiagramSvg"/>.
/// </summary>
public enum ChordDiagramVisibility
{
    Full = 0,
    StringsAndRootOnly = 1,
    PartialHint = 2,
    Hidden = 3
}

/// <summary>
/// Controls what text appears inside fretted chord diagram dots.
/// </summary>
public enum ChordDotLabelMode
{
    Fingers = 0,
    Notes = 1,
    None = 2
}

/// <summary>
/// Per-string playback feedback used during arpeggio checks or chord verification.
/// </summary>
public enum StringFeedbackStatus
{
    Neutral = 0,
    Clean = 1,
    MutedOrWrong = 2
}

/// <summary>
/// Represents a specific string/fret position on <see cref="InteractiveFretboardSvg"/>.
/// </summary>
public sealed record FretboardPosition(
    int StringNumber,
    int Fret,
    int? MidiNote = null,
    PitchClass? PitchClass = null,
    string? Label = null);

/// <summary>
/// Visual highlight state for a marker on <see cref="InteractiveFretboardSvg"/>.
/// </summary>
public enum FretboardMarkerState
{
    Neutral = 0,
    Target = 1,
    Correct = 2,
    Wrong = 3,
    Played = 4,
    Root = 5
}

/// <summary>
/// Highlight marker placed at a specific string and fret on <see cref="InteractiveFretboardSvg"/>.
/// </summary>
public sealed record FretboardMarker(
    int StringNumber,
    int Fret,
    FretboardMarkerState State = FretboardMarkerState.Target,
    string? CustomLabel = null);

/// <summary>
/// Visual highlight state for an item rendered on <see cref="MusicalStaffSvg"/>.
/// </summary>
public enum StaffNoteHighlight
{
    Normal = 0,
    Active = 1,
    Correct = 2,
    Wrong = 3
}

/// <summary>
/// Note or rest descriptor rendered by <see cref="MusicalStaffSvg"/>.
/// <see cref="StaffStepsFromE4"/> uses diatonic steps relative to bottom treble staff line E4 (0 = E4, 4 = B4, 8 = F5).
/// </summary>
public sealed record StaffNoteItem(
    int StaffStepsFromE4,
    RhythmDurationKind Duration = RhythmDurationKind.Quarter,
    string Accidental = "",
    string? Label = null,
    StaffNoteHighlight Highlight = StaffNoteHighlight.Normal)
{
    public static StaffNoteItem FromMelodyPrompt(
        MelodyNotePrompt prompt,
        string? label = null,
        StaffNoteHighlight highlight = StaffNoteHighlight.Normal)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        return new StaffNoteItem(
            prompt.StaffStepsFromE4,
            prompt.Duration,
            prompt.Accidental,
            label ?? NoteNameHelper.ToSymbol(prompt.PitchClass),
            highlight);
    }

    public static StaffNoteItem FromWrittenMidi(
        int writtenMidiNote,
        RhythmDurationKind duration = RhythmDurationKind.Quarter,
        bool preferFlats = false,
        string? label = null,
        StaffNoteHighlight highlight = StaffNoteHighlight.Normal)
    {
        var (steps, accidental, pc) = SvgNotationHelper.ResolveStaffPosition(writtenMidiNote, preferFlats);
        return new StaffNoteItem(
            steps,
            duration,
            accidental,
            label ?? NoteNameHelper.ToSymbol(pc, preferFlats),
            highlight);
    }

    public static StaffNoteItem FromSoundingMidi(
        int soundingMidiNote,
        RhythmDurationKind duration = RhythmDurationKind.Quarter,
        bool preferFlats = false,
        string? label = null,
        StaffNoteHighlight highlight = StaffNoteHighlight.Normal) =>
        FromWrittenMidi(soundingMidiNote + 12, duration, preferFlats, label, highlight);

    public static StaffNoteItem Rest(
        RhythmDurationKind restKind,
        string? label = null,
        StaffNoteHighlight highlight = StaffNoteHighlight.Normal) =>
        new(4, restKind, string.Empty, label, highlight);
}

internal static class SvgNotationHelper
{
    private static readonly int[] NaturalSemitones = [0, 2, 4, 5, 7, 9, 11];

    public static string Inv(double value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string ToRomanNumeral(int fret)
    {
        if (fret <= 0)
        {
            return string.Empty;
        }

        return fret switch
        {
            1 => "I",
            2 => "II",
            3 => "III",
            4 => "IV",
            5 => "V",
            6 => "VI",
            7 => "VII",
            8 => "VIII",
            9 => "IX",
            10 => "X",
            11 => "XI",
            12 => "XII",
            13 => "XIII",
            14 => "XIV",
            15 => "XV",
            16 => "XVI",
            17 => "XVII",
            18 => "XVIII",
            19 => "XIX",
            20 => "XX",
            21 => "XXI",
            22 => "XXII",
            23 => "XXIII",
            24 => "XXIV",
            _ => fret.ToString(CultureInfo.InvariantCulture)
        };
    }

    public static bool IsRest(RhythmDurationKind duration) => duration is
        RhythmDurationKind.WholeRest or
        RhythmDurationKind.HalfRest or
        RhythmDurationKind.QuarterRest or
        RhythmDurationKind.EighthRest or
        RhythmDurationKind.SixteenthRest;

    public static bool IsDotted(RhythmDurationKind duration) => duration is
        RhythmDurationKind.DottedHalf or
        RhythmDurationKind.DottedQuarter or
        RhythmDurationKind.DottedEighth;

    public static bool IsHollowHead(RhythmDurationKind duration) => duration is
        RhythmDurationKind.Whole or
        RhythmDurationKind.DottedHalf or
        RhythmDurationKind.Half;

    public static bool HasStem(RhythmDurationKind duration) =>
        !IsRest(duration) && duration != RhythmDurationKind.Whole;

    public static int GetBeamCount(RhythmDurationKind duration) => duration switch
    {
        RhythmDurationKind.Eighth or RhythmDurationKind.DottedEighth => 1,
        RhythmDurationKind.Sixteenth => 2,
        _ => 0
    };

    public static (int StaffStepsFromE4, string Accidental, PitchClass PitchClass) ResolveStaffPosition(
        int writtenMidiNote,
        bool preferFlats)
    {
        var pc = NoteNameHelper.MidiToPitchClass(writtenMidiNote);
        var isSharpOrFlat = !NaturalSemitones.Contains((int)pc);

        if (!isSharpOrFlat)
        {
            return (DiatonicStep(writtenMidiNote) - DiatonicStep(64), string.Empty, pc);
        }

        var naturalMidi = preferFlats ? writtenMidiNote + 1 : writtenMidiNote - 1;
        var accidental = preferFlats ? "b" : "#";
        return (DiatonicStep(naturalMidi) - DiatonicStep(64), accidental, pc);
    }

    private static int DiatonicStep(int naturalMidi)
    {
        var octave = (naturalMidi / 12) - 1;
        var pc = ((naturalMidi % 12) + 12) % 12;
        var letterIndex = Array.IndexOf(NaturalSemitones, pc);
        if (letterIndex < 0)
        {
            letterIndex = 0;
        }

        return (octave * 7) + letterIndex;
    }
}
