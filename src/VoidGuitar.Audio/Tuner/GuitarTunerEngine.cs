namespace VoidGuitar.Audio;

public enum TunerDirection
{
    None = 0,
    Flat = 1,
    InTune = 2,
    Sharp = 3
}

/// <summary>
/// Named guitar tuning preset or custom string tuning (low string 6 .. high string 1).
/// </summary>
public sealed record GuitarTunerTuning
{
    public static GuitarTunerTuning Standard { get; } =
        FromMidiNotes("Standard (E A D G B E)", [40, 45, 50, 55, 59, 64]);

    public static GuitarTunerTuning HalfStepDown { get; } =
        FromMidiNotes("Eb Standard (Eb Ab Db Gb Bb Eb)", [39, 44, 49, 54, 58, 63]);

    public static GuitarTunerTuning DStandard { get; } =
        FromMidiNotes("D Standard (D G C F A D)", [38, 43, 48, 53, 57, 62]);

    public static GuitarTunerTuning CSharpStandard { get; } =
        FromMidiNotes("C# Standard (C# F# B E G# C#)", [37, 42, 47, 52, 56, 61]);

    public static GuitarTunerTuning CStandard { get; } =
        FromMidiNotes("C Standard (C F Bb Eb G C)", [36, 41, 46, 51, 55, 60]);

    public static GuitarTunerTuning BBaritone { get; } =
        FromMidiNotes("B Baritone (B E A D F# B)", [35, 40, 45, 50, 54, 59]);

    public static GuitarTunerTuning DropD { get; } =
        FromMidiNotes("Drop D (D A D G B E)", [38, 45, 50, 55, 59, 64]);

    public static GuitarTunerTuning DropCSharp { get; } =
        FromMidiNotes("Drop C# (C# G# C# F# A# D#)", [37, 44, 49, 54, 58, 63]);

    public static GuitarTunerTuning DropC { get; } =
        FromMidiNotes("Drop C (C G C F A D)", [36, 43, 48, 53, 57, 62]);

    public static GuitarTunerTuning DropB { get; } =
        FromMidiNotes("Drop B (B F# B E G# C#)", [35, 42, 47, 52, 56, 61]);

    public static GuitarTunerTuning DropA { get; } =
        FromMidiNotes("Drop A (A E A D F# B)", [33, 40, 45, 50, 54, 59]);

    public static GuitarTunerTuning OpenG { get; } =
        FromMidiNotes("Open G (D G D G B D)", [38, 43, 50, 55, 59, 62]);

    public static GuitarTunerTuning OpenD { get; } =
        FromMidiNotes("Open D (D A D F# A D)", [38, 45, 50, 54, 57, 62]);

    public static GuitarTunerTuning OpenE { get; } =
        FromMidiNotes("Open E (E B E G# B E)", [40, 47, 52, 56, 59, 64]);

    public static GuitarTunerTuning OpenC { get; } =
        FromMidiNotes("Open C (C G C G C E)", [36, 43, 48, 55, 60, 64]);

    public static GuitarTunerTuning Dadgad { get; } =
        FromMidiNotes("DADGAD (D A D G A D)", [38, 45, 50, 55, 57, 62]);

    public static GuitarTunerTuning DoubleDropD { get; } =
        FromMidiNotes("Double Drop D (D A D G B D)", [38, 45, 50, 55, 59, 62]);

    public string Name { get; }
    public IReadOnlyList<int> StringMidiNotesLowToHigh { get; }
    public IReadOnlyList<double> StringFrequenciesHzLowToHigh { get; }

    private GuitarTunerTuning(string name, int[] midiNotes, double[] frequenciesHz)
    {
        Name = name;
        StringMidiNotesLowToHigh = midiNotes;
        StringFrequenciesHzLowToHigh = frequenciesHz;
    }

    public static GuitarTunerTuning FromMidiNotes(string name, ReadOnlySpan<int> midiNotesLowToHigh)
    {
        if (midiNotesLowToHigh.Length != 6)
        {
            throw new ArgumentException("Tuning must specify exactly 6 strings (6th..1st).", nameof(midiNotesLowToHigh));
        }

        int[] midi = midiNotesLowToHigh.ToArray();
        double[] freqs = new double[6];
        for (int i = 0; i < 6; i++)
        {
            freqs[i] = GuitarNoteFrequencies.MidiToFrequency(midi[i]);
        }

        return new GuitarTunerTuning(name, midi, freqs);
    }

    public static GuitarTunerTuning FromFrequenciesHz(string name, ReadOnlySpan<double> frequenciesLowToHigh)
    {
        if (frequenciesLowToHigh.Length != 6)
        {
            throw new ArgumentException("Tuning must specify exactly 6 strings (6th..1st).", nameof(frequenciesLowToHigh));
        }

        double[] freqs = frequenciesLowToHigh.ToArray();
        int[] midi = new int[6];
        for (int i = 0; i < 6; i++)
        {
            if (freqs[i] <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(frequenciesLowToHigh), "String frequency must be positive.");
            }

            midi[i] = (int)Math.Round(GuitarNoteFrequencies.FrequencyToMidi(freqs[i]));
        }

        return new GuitarTunerTuning(name, midi, freqs);
    }

    /// <summary>
    /// Converts guitar string number (6 = lowest E2 .. 1 = highest E4) to 0-based low-to-high index (0..5).
    /// </summary>
    public static int StringNumberToIndex(int stringNumber)
    {
        if (stringNumber is < 1 or > 6)
        {
            throw new ArgumentOutOfRangeException(nameof(stringNumber), "Guitar string number must be 1..6.");
        }

        return 6 - stringNumber;
    }

    public static int IndexToStringNumber(int indexLowToHigh)
    {
        if ((uint)indexLowToHigh >= 6u)
        {
            throw new ArgumentOutOfRangeException(nameof(indexLowToHigh));
        }

        return 6 - indexLowToHigh;
    }
}

public readonly record struct GuitarTunerReading(
    bool HasSignal,
    float DetectedFrequencyHz,
    int TargetStringNumber,
    string TargetNoteName,
    double TargetFrequencyHz,
    string ChromaticNoteName,
    float CentsOffset,
    float RawCentsDeviation,
    bool IsInTune,
    TunerDirection Direction,
    float Confidence)
{
    public static GuitarTunerReading NoSignal =>
        new(false, 0f, 0, "--", 0.0, "--", 0f, 0f, false, TunerDirection.None, 0f);
}

/// <summary>
/// Guitar &amp; chromatic tuner matching <see cref="YinPitchDetector"/> output against
/// standard, Drop D, Half-Step Down, or custom 6-string tunings, with optional manual string lock
/// and reference tone synthesis via <see cref="ChordPreviewSynthesizer"/>.
/// </summary>
public sealed class GuitarTunerEngine
{
    private int? _lockedStringNumber;

    public GuitarTunerEngine(GuitarTunerTuning? tuning = null, float inTuneToleranceCents = 3.0f)
    {
        Tuning = tuning ?? GuitarTunerTuning.Standard;
        InTuneToleranceCents = Math.Clamp(inTuneToleranceCents, 0.5f, 20.0f);
    }

    public GuitarTunerTuning Tuning { get; set; }
    public float InTuneToleranceCents { get; set; }
    public float MinimumPitchConfidence { get; set; } = 0.70f;
    public double ReferencePitchHz { get; set; } = 440.0;

    public double ScaleFrequency(double baseFrequencyHz) =>
        baseFrequencyHz * (Math.Clamp(ReferencePitchHz, 415.0, 466.0) / 440.0);

    /// <summary>
    /// Optional manually locked string number (6 = lowest string .. 1 = highest string; null = auto nearest string).
    /// </summary>
    public int? LockedStringNumber
    {
        get => _lockedStringNumber;
        set
        {
            if (value is not null and (< 1 or > 6))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "String number must be 1..6 or null.");
            }

            _lockedStringNumber = value;
        }
    }

    public GuitarTunerReading ProcessPitch(PitchDetectionResult pitch)
    {
        if (!pitch.HasPitch || pitch.FrequencyHz <= 0f || pitch.Confidence < MinimumPitchConfidence)
        {
            return GuitarTunerReading.NoSignal;
        }

        int targetIndex = _lockedStringNumber.HasValue
            ? GuitarTunerTuning.StringNumberToIndex(_lockedStringNumber.Value)
            : FindNearestStringIndex(pitch.FrequencyHz);

        return BuildReadingForIndex(pitch, targetIndex);
    }

    public GuitarTunerReading ProcessPitchForString(PitchDetectionResult pitch, int stringNumber)
    {
        if (!pitch.HasPitch || pitch.FrequencyHz <= 0f || pitch.Confidence < MinimumPitchConfidence)
        {
            return GuitarTunerReading.NoSignal;
        }

        int targetIndex = GuitarTunerTuning.StringNumberToIndex(stringNumber);
        return BuildReadingForIndex(pitch, targetIndex);
    }

    private GuitarTunerReading BuildReadingForIndex(PitchDetectionResult pitch, int targetIndex)
    {
        int stringNumber = GuitarTunerTuning.IndexToStringNumber(targetIndex);
        double baseTargetHz = Tuning.StringFrequenciesHzLowToHigh[targetIndex];
        double targetHz = ScaleFrequency(baseTargetHz);
        (_, string targetNoteName, _, _) = GuitarNoteFrequencies.FrequencyToPitchInfo(baseTargetHz);

        double rawCents = 1200.0 * Math.Log2(pitch.FrequencyHz / targetHz);
        float clampedCents = Math.Clamp((float)rawCents, -50f, 50f);
        bool isInTune = Math.Abs(rawCents) <= InTuneToleranceCents;

        TunerDirection direction = isInTune
            ? TunerDirection.InTune
            : (rawCents < 0.0 ? TunerDirection.Flat : TunerDirection.Sharp);

        return new GuitarTunerReading(
            HasSignal: true,
            DetectedFrequencyHz: pitch.FrequencyHz,
            TargetStringNumber: stringNumber,
            TargetNoteName: targetNoteName,
            TargetFrequencyHz: targetHz,
            ChromaticNoteName: pitch.NoteName,
            CentsOffset: clampedCents,
            RawCentsDeviation: (float)rawCents,
            IsInTune: isInTune,
            Direction: direction,
            Confidence: pitch.Confidence);
    }

    public GuitarTunerReading DetectFromSamples(
        ReadOnlySpan<float> samples,
        int sampleRate,
        YinPitchDetector? pitchDetector = null)
    {
        YinPitchDetector detector = pitchDetector ?? new YinPitchDetector();
        PitchDetectionResult pitch = detector.Detect(samples, sampleRate);
        return ProcessPitch(pitch);
    }

    public void PlayReferenceTone(
        int stringNumber,
        ChordPreviewSynthesizer previewSynthesizer,
        int sampleRate = 48000,
        double durationSeconds = 1.6)
    {
        ArgumentNullException.ThrowIfNull(previewSynthesizer);
        int index = GuitarTunerTuning.StringNumberToIndex(stringNumber);
        double freq = ScaleFrequency(Tuning.StringFrequenciesHzLowToHigh[index]);
        previewSynthesizer.TriggerNote(freq, sampleRate, startSamplePosition: -1, durationSeconds);
    }

    public float[] RenderReferenceTonePcm(
        int stringNumber,
        ChordPreviewSynthesizer previewSynthesizer,
        int sampleRate = 48000,
        double durationSeconds = 1.6)
    {
        ArgumentNullException.ThrowIfNull(previewSynthesizer);
        int index = GuitarTunerTuning.StringNumberToIndex(stringNumber);
        double freq = ScaleFrequency(Tuning.StringFrequenciesHzLowToHigh[index]);
        return previewSynthesizer.RenderNotePcm(freq, sampleRate, durationSeconds);
    }

    public int FindNearestStringIndex(float detectedFrequencyHz)
    {
        if (!float.IsFinite(detectedFrequencyHz) || detectedFrequencyHz <= 0f)
        {
            return 0;
        }

        int bestIndex = 0;
        double bestAbsCents = double.MaxValue;

        for (int i = 0; i < 6; i++)
        {
            double targetHz = ScaleFrequency(Tuning.StringFrequenciesHzLowToHigh[i]);
            double absCents = Math.Abs(1200.0 * Math.Log2(detectedFrequencyHz / targetHz));
            if (absCents < bestAbsCents)
            {
                bestAbsCents = absCents;
                bestIndex = i;
            }
        }

        return bestIndex;
    }
}
