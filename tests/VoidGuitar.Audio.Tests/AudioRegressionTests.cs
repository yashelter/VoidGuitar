using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Audio.Tests;

public sealed class AudioRegressionTests
{
    private const int SAMPLE_RATE = 48000;
    private const int FRAME_LENGTH = 4096;

    [Fact]
    public void PartialFftMatchesFullHannWindowAtSharedBins()
    {
        GuitarSignalSynthesizer synth = new();
        float[] sample = synth.SynthesizeChord("Am", 1, 0.8);
        ReadOnlySpan<float> frame = sample.AsSpan(SAMPLE_RATE / 4, FRAME_LENGTH);
        FftProcessor full = new(FRAME_LENGTH);
        FftProcessor padded = new(FRAME_LENGTH * 2);
        float[] expected = new float[full.SpectrumLength];
        float[] actual = new float[padded.SpectrumLength];
        full.ComputeMagnitudeSpectrum(frame, expected);
        padded.ComputeMagnitudeSpectrum(frame, actual);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], actual[2 * i], 5);
        }
    }

    [Fact]
    public void EveryPrimaryShapeHasMatchingFretsAndTarget()
    {
        foreach (Chord chord in DefaultChordCatalog.All)
        {
            ChordShape shape = chord.PrimaryShape!;
            Assert.Equal(shape.Positions.OrderByDescending(p => p.StringNumber).Select(p => p.Fret),
                GuitarChordPresets.GetFrets(chord.Symbol).ToArray());
            Assert.Equal((int)chord.RootNote, ChordRecognitionCatalog.Get(chord.Symbol).RootPitchClass);
        }
    }

    [Fact]
    public void CapoTransposesBassQualityAndForbiddenNotes()
    {
        const int CAPO = 2;
        Chord chord = DefaultChordCatalog.FindBySymbol("C")!;
        ChordRecognitionTarget target = ChordRecognitionCatalog.Create(chord, chord.PrimaryShape!, Tuning.DropD, CAPO);
        ChordRecognitionTarget expected = ChordRecognitionCatalog.Get("D");
        Assert.Equal(expected.BassPitchClass, target.BassPitchClass);
        Assert.Equal(expected.RequiredPitchClassMask, target.RequiredPitchClassMask);
        Assert.Equal(expected.ForbiddenPitchClassMask, target.ForbiddenPitchClassMask);
        Assert.Equal(Tuning.DropD.GetFrequencyHz(6, 0, CAPO), Assert.Single(target.MutedStringFrequenciesHz));
    }

    [Fact]
    public void LiveBlankingUsesMonotonicTimePlusLatencyDespiteUnrelatedSampleCounters()
    {
        const int DELAY_MS = 100;
        TestClock clock = new();
        MetronomeBlankingWindow window = new(clock: clock) { MeasuredLatency = TimeSpan.FromMilliseconds(DELAY_MS) };
        MetronomeEngine metronome = new(blankingWindow: window);
        metronome.Start(anchorSamplePosition: SAMPLE_RATE);
        metronome.RenderSamples(new float[FRAME_LENGTH], SAMPLE_RATE, SAMPLE_RATE);
        Assert.False(window.IsBlanked(TimeSpan.Zero));
        Assert.True(window.IsBlanked(TimeSpan.FromMilliseconds(DELAY_MS)));
    }

    [Fact]
    public void ChangingSubdivisionKeepsTheNextBeatAndNewStepLength()
    {
        const int BEAT = SAMPLE_RATE / 2;
        MetronomeOptions options = new() { Bpm = 120, Subdivision = MetronomeSubdivision.Quarter };
        MetronomeEngine engine = new(options);
        List<MetronomeBeatEvent> beats = [];
        engine.BeatTriggered += beats.Add;
        engine.Start(anchorSamplePosition: 0);
        engine.RenderSamples(new float[FRAME_LENGTH], 0, SAMPLE_RATE);
        engine.Configure(options with { Subdivision = MetronomeSubdivision.Sixteenth });
        engine.RenderSamples(new float[BEAT * 2 - FRAME_LENGTH], FRAME_LENGTH, SAMPLE_RATE);
        Assert.Equal(BEAT, beats[1].SamplePosition);
        Assert.Equal(BEAT / 4, beats[2].SamplePosition - beats[1].SamplePosition);
    }

    [Fact]
    public void LongSequenceRetainsFirstAndLastNoteAndReportsPendingActivity()
    {
        const int COUNT = 17;
        const double INTERVAL = 0.1;
        ChordPreviewSynthesizer preview = new();
        preview.TriggerSequence(Enumerable.Repeat(220.0, COUNT).ToArray(), INTERVAL, SAMPLE_RATE,
            FRAME_LENGTH, INTERVAL);
        float[] frame = new float[FRAME_LENGTH];
        Assert.Equal(FRAME_LENGTH, preview.RenderSamples(frame, 0, SAMPLE_RATE));
        Assert.All(frame, x => Assert.Equal(0f, x));
        Assert.True(preview.RenderSamples(frame, FRAME_LENGTH, SAMPLE_RATE) > 0);
        Assert.Contains(frame, x => x != 0f);
        long last = FRAME_LENGTH + (COUNT - 1) * (long)(SAMPLE_RATE * INTERVAL);
        Assert.True(preview.RenderSamples(frame, last, SAMPLE_RATE) > 0);
        Assert.Contains(frame, x => x != 0f);
    }

    [Fact]
    public void DominantSeventhDoesNotConfirmMajorTriad()
    {
        GuitarSignalSynthesizer synth = new();
        float[] sample = synth.SynthesizeChord("C7", 1, 0.8);
        ChordRecognitionEngine engine = new();
        ChordRecognitionResult result = engine.EvaluateWindow(sample.AsSpan(SAMPLE_RATE / 4, FRAME_LENGTH * 2),
            SAMPLE_RATE, ChordRecognitionCatalog.Get("C"), ChordVerificationMode.Strict);
        Assert.NotEqual(ChordRecognitionStatus.Confirmed, result.Status);
    }

    [Fact]
    public async Task ChromaSnapshotSurvivesSubsequentFramesAndResetAsync()
    {
        GuitarSignalSynthesizer synth = new();
        await using SimulatedAudioInputService input = new();
        await using LiveAudioAnalysisSession session = new(input, analysisFftSize: FRAME_LENGTH);
        session.Mode = AudioAnalysisMode.ChordVerification;
        List<LiveChordVerificationResult> frames = [];
        session.ChordEvaluated += frames.Add;
        float[] sample = synth.SynthesizeChord("Am", 1, 0.8);
        session.ProcessFrame(sample.AsSpan(SAMPLE_RATE / 4, FRAME_LENGTH), SAMPLE_RATE);
        ChromaSnapshot first = Assert.Single(frames).ChromaSnapshot;
        float[] expected = first[..].ToArray();
        Assert.Contains(expected, x => x > 0);
        session.ProcessFrame(new float[FRAME_LENGTH], SAMPLE_RATE);
        session.Reset();
        ChromaSnapshot preserved = frames[0].ChromaSnapshot;
        Assert.Equal(expected, preserved[..].ToArray());
    }

    private sealed class TestClock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
