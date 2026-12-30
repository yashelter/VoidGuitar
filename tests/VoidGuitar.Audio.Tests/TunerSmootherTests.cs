using VoidGuitar.Audio;

namespace VoidGuitar.Audio.Tests;

public sealed class TunerSmootherTests
{
    [Fact]
    public void Smoother_RejectsSingleFramePluckSpike()
    {
        var smoother = new TunerPitchSmoother();
        smoother.Push(-8f);
        smoother.Push(-8f);
        float afterSpike = smoother.Push(35f);
        float afterReturn = smoother.Push(-8f);

        Assert.InRange(afterSpike, -8.5f, -7.5f);
        Assert.InRange(afterReturn, -8.5f, -7.5f);
    }

    [Fact]
    public void Smoother_RejectsTwoConsecutiveGlitchSpikesAndRateLimitsJumps()
    {
        var smoother = new TunerPitchSmoother();
        smoother.Push(-6f);
        smoother.Push(-6f);
        smoother.Push(-6f);
        float s1 = smoother.Push(45f);
        float s2 = smoother.Push(48f);
        float s3 = smoother.Push(-6f);

        Assert.InRange(s1, -6.5f, -5.5f);
        Assert.InRange(s2, -6.5f, -5.5f);
        Assert.InRange(s3, -6.5f, -5.5f);

        // Even on a sustained step change, per-frame movement stays slew-rate limited (<= 7.5 cents/frame)
        float prev = s3;
        for (int i = 0; i < 4; i++)
        {
            float next = smoother.Push(30f);
            Assert.True(Math.Abs(next - prev) <= 7.51f, $"Expected slew-limited step <= 7.5c, got {Math.Abs(next - prev):F2}c.");
            prev = next;
        }
    }

    [Fact]
    public void HistoryBuffer_CopiesNewestFirstAndWrapsCleanly()
    {
        var buffer = new TunerPitchHistoryBuffer(5);
        buffer.Push(1f);
        buffer.Push(2f);
        buffer.Push(3f);
        buffer.Push(4f);
        buffer.Push(5f);
        buffer.Push(6f);

        float[] snapshot = new float[buffer.Count];
        int copied = buffer.CopyNewestFirst(snapshot);

        Assert.Equal(5, copied);
        Assert.Equal([6f, 5f, 4f, 3f, 2f], snapshot);
    }

    [Fact]
    public void TunerEngine_ScalesTargetFrequenciesWithReferenceA4()
    {
        var engine = new GuitarTunerEngine(GuitarTunerTuning.Standard) { ReferencePitchHz = 442.0 };
        float scaledA2 = 110.5f;
        var pitch = new PitchDetectionResult(true, scaledA2, 45, "A2", "A", 0f, 0.95f);

        var reading = engine.ProcessPitch(pitch);
        Assert.True(reading.HasSignal);
        Assert.Equal(5, reading.TargetStringNumber);
        Assert.True(reading.IsInTune);
        Assert.InRange(reading.CentsOffset, -0.1f, 0.1f);
    }

    [Fact]
    public void ExpandedTunings_ContainValidLowToHighFrequencies()
    {
        GuitarTunerTuning[] tunings =
        [
            GuitarTunerTuning.Standard,
            GuitarTunerTuning.HalfStepDown,
            GuitarTunerTuning.DStandard,
            GuitarTunerTuning.CSharpStandard,
            GuitarTunerTuning.CStandard,
            GuitarTunerTuning.BBaritone,
            GuitarTunerTuning.DropD,
            GuitarTunerTuning.DropCSharp,
            GuitarTunerTuning.DropC,
            GuitarTunerTuning.DropB,
            GuitarTunerTuning.DropA,
            GuitarTunerTuning.OpenG,
            GuitarTunerTuning.OpenD,
            GuitarTunerTuning.OpenE,
            GuitarTunerTuning.OpenC,
            GuitarTunerTuning.Dadgad,
            GuitarTunerTuning.DoubleDropD
        ];

        foreach (var tuning in tunings)
        {
            Assert.Equal(6, tuning.StringFrequenciesHzLowToHigh.Count);
            for (int i = 1; i < 6; i++)
            {
                Assert.True(
                    tuning.StringFrequenciesHzLowToHigh[i] > tuning.StringFrequenciesHzLowToHigh[i - 1],
                    $"Expected ascending frequencies for {tuning.Name}");
            }
        }
    }

    [Fact]
    public void DropA_LowString55HzAndFlat_DetectedWithoutOctaveJump()
    {
        var synth = new GuitarSignalSynthesizer();
        var detector = new YinPitchDetector();
        var engine = new GuitarTunerEngine(GuitarTunerTuning.DropA);

        // Flat Drop A 6th string (-20 cents => ~54.37 Hz, previously below old 60 Hz cutoff!)
        double flatA1 = 55.0 * Math.Pow(2.0, -20.0 / 1200.0);
        float[] samples = synth.SynthesizeNote(flatA1, durationSeconds: 0.25, amplitude: 0.75, new GuitarSynthOptions
        {
            SampleRate = 48000,
            NoiseLevel = 0.001f,
            Seed = 42
        });

        var reading = engine.DetectFromSamples(samples.AsSpan(2048, 4096), 48000, detector);
        Assert.True(reading.HasSignal);
        Assert.Equal(6, reading.TargetStringNumber);
        Assert.Equal(TunerDirection.Flat, reading.Direction);
        Assert.InRange(reading.CentsOffset, -22.5f, -17.5f);
    }

    [Fact]
    public void RenderReferenceTonePcm_ScalesWithReferencePitchA4()
    {
        var engine = new GuitarTunerEngine(GuitarTunerTuning.Standard) { ReferencePitchHz = 432.0 };
        var previewSynth = new ChordPreviewSynthesizer();
        float[] pcm = engine.RenderReferenceTonePcm(5, previewSynth, sampleRate: 48000, durationSeconds: 0.4);

        // At A4 = 432 Hz, 5th string A2 must sound at 108.0 Hz instead of 110.0 Hz.
        var detected = new YinPitchDetector().Detect(pcm.AsSpan(2048, 4096), 48000);
        Assert.True(detected.HasPitch);
        Assert.InRange(detected.FrequencyHz, 107.4f, 108.6f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfirmationChime_HasSmoothClickFreeEnvelopeAndPitchedBellFrequencies(bool completeChord)
    {
        var synth = new ChordPreviewSynthesizer();
        float[] pcm = synth.RenderConfirmationChimePcm(completeChord, sampleRate: 48000, durationSeconds: 0.85);

        // Zero-click onset and clean release back to silence
        Assert.Equal(0f, pcm[0], 5);
        Assert.True(Math.Abs(pcm[1]) < 0.002f, "Expected smooth click-free attack on sample 1.");
        Assert.Equal(0f, pcm[^1], 5);

        // Comfortable non-clipping peak amplitude and no harsh sample-to-sample discontinuities
        float peak = 0f;
        float maxStep = 0f;
        for (int i = 0; i < pcm.Length; i++)
        {
            peak = Math.Max(peak, Math.Abs(pcm[i]));
            if (i > 0)
            {
                maxStep = Math.Max(maxStep, Math.Abs(pcm[i] - pcm[i - 1]));
            }
        }

        Assert.InRange(peak, 0.12f, 0.65f);
        Assert.True(maxStep < 0.08f, $"Chime contains abrupt step discontinuity: {maxStep:F4}");

        // First note is warm D5 (~587.33 Hz)
        var detector = new YinPitchDetector();
        var firstNote = detector.Detect(pcm.AsSpan(256, 2048), 48000);
        Assert.True(firstNote.HasPitch);
        Assert.InRange(firstNote.FrequencyHz, 580f, 595f);

        if (!completeChord)
        {
            // Second note in single-string confirmation rings out cleanly on A5 (~880 Hz)
            var secondNote = detector.Detect(pcm.AsSpan(7200, 4096), 48000);
            Assert.True(secondNote.HasPitch);
            Assert.Equal("A", secondNote.PitchClass);
            Assert.InRange(secondNote.FrequencyHz, 870f, 890f);
        }
        else
        {
            // Final note in full-guitar arpeggio resolves cleanly on D6 (~1174.66 Hz)
            var finalNote = detector.Detect(pcm.AsSpan(12500, 4096), 48000);
            Assert.True(finalNote.HasPitch);
            Assert.Equal("D", finalNote.PitchClass);
            Assert.InRange(finalNote.FrequencyHz, 1160f, 1190f);
        }
    }

    [Theory]
    [InlineData(82.4069)]
    [InlineData(110.0)]
    public void YinDetector_RecoversTrueFundamentalWhenSecondAndThirdHarmonicsOvertakeDuringDecay(double fundamentalHz)
    {
        const int sampleRate = 48000;
        float[] samples = new float[4096];
        for (int i = 0; i < samples.Length; i++)
        {
            double t = (double)i / sampleRate;
            // Weak decayed fundamental (0.28) dominated by 2nd harmonic (1.0) and 3rd harmonic (0.65)
            samples[i] = (float)(
                0.28 * Math.Sin(2.0 * Math.PI * fundamentalHz * t) +
                1.00 * Math.Sin(2.0 * Math.PI * (2.0 * fundamentalHz) * t + 0.3) +
                0.65 * Math.Sin(2.0 * Math.PI * (3.0 * fundamentalHz) * t + 0.7));
        }

        var pitch = new YinPitchDetector().Detect(samples, sampleRate);
        Assert.True(pitch.HasPitch);
        double centsError = Math.Abs(1200.0 * Math.Log2(pitch.FrequencyHz / fundamentalHz));
        Assert.True(centsError < 2.5, $"Expected {fundamentalHz:F2} Hz fundamental, got {pitch.FrequencyHz:F2} Hz ({centsError:F2} c).");
    }
}
