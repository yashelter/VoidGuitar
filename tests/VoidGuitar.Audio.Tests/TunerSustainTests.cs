namespace VoidGuitar.Audio.Tests;

public sealed class TunerSustainTests
{
    private const int SAMPLE_RATE = 48000;
    private const int FRAME_SIZE = 1024;
    private const float OPEN_GATE_DB = -40f;
    private const float NOISE_FLOOR_DB = -60f;

    [Theory]
    [InlineData(82.4069)]
    [InlineData(110.0)]
    [InlineData(329.6276)]
    public async Task Tuner_TracksDecayingPitchBelowOpeningGateAsync(double frequencyHz)
    {
        await using SimulatedAudioInputService input = new();
        await using LiveAudioAnalysisSession session = new(input);
        session.ApplyCalibration(NOISE_FLOOR_DB, OPEN_GATE_DB - NOISE_FLOOR_DB, 0.5, 0.65, false);

        float[] note = CreateNote(frequencyHz);
        Feed(session, note);
        Assert.True(session.LatestPitch.HasPitch);

        ScaleToRmsDb(note, -48f);
        Feed(session, note);

        Assert.True(session.LatestLevel.RmsDb < OPEN_GATE_DB);
        Assert.True(session.LatestPitch.HasPitch,
            $"Pitch lost at RMS {session.LatestLevel.RmsDb:F1} dB, gate {session.PitchDetector.NoiseGateDb:F1} dB, confidence {session.LatestPitch.Confidence:F2}.");
        Assert.InRange(Math.Abs(1200.0 * Math.Log2(session.LatestPitch.FrequencyHz / frequencyHz)), 0.0, 3.0);
    }

    [Theory]
    [InlineData(AudioAnalysisMode.TunerOnly)]
    [InlineData(AudioAnalysisMode.SingleNote)]
    public async Task QuietPitch_DoesNotOpenGateFromIdleAsync(AudioAnalysisMode mode)
    {
        await using SimulatedAudioInputService input = new();
        await using LiveAudioAnalysisSession session = new(input) { Mode = mode };
        session.ApplyCalibration(NOISE_FLOOR_DB, OPEN_GATE_DB - NOISE_FLOOR_DB, 0.5, 0.65, false);

        float[] note = CreateNote(110.0);
        ScaleToRmsDb(note, -48f);
        Feed(session, note);

        Assert.False(session.LatestPitch.HasPitch);
    }

    [Fact]
    public async Task Tuner_ReclosesGateAfterSilenceAndResetAsync()
    {
        await using SimulatedAudioInputService input = new();
        await using LiveAudioAnalysisSession session = new(input);
        session.ApplyCalibration(NOISE_FLOOR_DB, OPEN_GATE_DB - NOISE_FLOOR_DB, 0.5, 0.65, false);

        float[] note = CreateNote(110.0);
        Feed(session, note);
        Assert.True(session.LatestPitch.HasPitch);

        Feed(session, new float[SAMPLE_RATE]);
        Assert.False(session.LatestPitch.HasPitch);
        ScaleToRmsDb(note, -48f);
        Feed(session, note);
        Assert.False(session.LatestPitch.HasPitch);

        ScaleToRmsDb(note, -20f);
        Feed(session, note);
        Assert.True(session.LatestPitch.HasPitch);
        session.Reset();
        ScaleToRmsDb(note, -48f);
        Feed(session, note);
        Assert.False(session.LatestPitch.HasPitch);
    }

    private static float[] CreateNote(double frequencyHz)
    {
        GuitarSignalSynthesizer synthesizer = new();
        float[] note = synthesizer.SynthesizeNote(frequencyHz, 0.5, 0.8, new GuitarSynthOptions { SampleRate = SAMPLE_RATE });
        return note.AsSpan(0, SAMPLE_RATE / 4).ToArray();
    }

    private static void ScaleToRmsDb(Span<float> samples, float rmsDb)
    {
        SignalLevelAnalyzer analyzer = new();
        float gain = MathF.Pow(10f, (rmsDb - analyzer.Analyze(samples).RmsDb) / 20f);
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] *= gain;
        }
    }

    private static void Feed(LiveAudioAnalysisSession session, ReadOnlySpan<float> samples)
    {
        for (int offset = 0; offset < samples.Length; offset += FRAME_SIZE)
        {
            session.ProcessFrame(samples.Slice(offset, Math.Min(FRAME_SIZE, samples.Length - offset)), SAMPLE_RATE, offset);
        }
    }
}
