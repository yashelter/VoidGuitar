namespace VoidGuitar.Audio;

/// <summary>
/// Pitch, MIDI, and frequency helpers for standard 6-string guitar tuning (E2-A2-D3-G3-B3-E4).
/// </summary>
public static class GuitarNoteFrequencies
{
    private static readonly string[] NoteNames =
    [
        "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"
    ];

    private static readonly string[] MidiNoteNames = BuildMidiNoteNames();

    private static string[] BuildMidiNoteNames()
    {
        var names = new string[128];
        for (int midi = 0; midi < 128; midi++)
        {
            int pc = midi % 12;
            int octave = (midi / 12) - 1;
            names[midi] = $"{NoteNames[pc]}{octave}";
        }

        return names;
    }

    /// <summary>
    /// Standard 6-string open MIDI notes from 6th string (low E2) to 1st string (high E4).
    /// </summary>
    public static ReadOnlySpan<int> StandardTuningMidi => [40, 45, 50, 55, 59, 64];

    /// <summary>
    /// Standard 6-string open frequencies (Hz) from 6th string (low E2 = 82.41 Hz) to 1st string (high E4 = 329.63 Hz).
    /// </summary>
    public static ReadOnlySpan<double> StandardTuningHz =>
    [
        82.4068892282175,
        110.0,
        146.8323839587038,
        195.99771799087463,
        246.94165062806206,
        329.6275569128699
    ];

    public static double MidiToFrequency(double midiNote)
        => 440.0 * Math.Pow(2.0, (midiNote - 69.0) / 12.0);

    public static double FrequencyToMidi(double frequencyHz)
        => 69.0 + 12.0 * Math.Log2(frequencyHz / 440.0);

    public static double FretToFrequency(int stringIndexLowToHigh, int fret, int capoFret = 0)
    {
        if ((uint)stringIndexLowToHigh >= 6u)
        {
            throw new ArgumentOutOfRangeException(nameof(stringIndexLowToHigh), "String index must be 0..5 (E2..E4).");
        }

        if (fret < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fret), "Fret cannot be negative.");
        }

        int midi = StandardTuningMidi[stringIndexLowToHigh] + fret + capoFret;
        return MidiToFrequency(midi);
    }

    public static (int MidiNote, string NoteName, string PitchClass, float CentsOffset) FrequencyToPitchInfo(double frequencyHz)
    {
        double exactMidi = FrequencyToMidi(frequencyHz);
        int nearestMidi = (int)Math.Round(exactMidi, MidpointRounding.AwayFromZero);
        float cents = (float)((exactMidi - nearestMidi) * 100.0);

        int pc = ((nearestMidi % 12) + 12) % 12;
        string pitchClass = NoteNames[pc];
        string noteName = (uint)nearestMidi < 128u
            ? MidiNoteNames[nearestMidi]
            : $"{pitchClass}{(nearestMidi / 12) - 1}";

        return (nearestMidi, noteName, pitchClass, cents);
    }

    public static int PitchClassFromMidi(int midiNote) => ((midiNote % 12) + 12) % 12;

    public static string PitchClassName(int pitchClass)
        => NoteNames[((pitchClass % 12) + 12) % 12];
}
