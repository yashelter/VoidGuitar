using System.Diagnostics;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio.Tests;

public class T04PitchAndOnsetTests
{
    private const int SampleRate = 48000;

    [Fact]
    public void NoiseFloorCalibrator_ShouldCalibrateAboveAmbientNoiseAndGateQuietFrames()
    {
        var calibrator = new NoiseFloorCalibrator(marginDb: 8f);
        calibrator.BeginCalibration(durationSeconds: 0.5, sampleRate: SampleRate);

        var rng = new Random(123);
        float[] ambient = new float[1024];
        bool completed = false;
        for (int frame = 0; frame < 30 && !completed; frame++)
        {
            for (int i = 0; i < ambient.Length; i++)
            {
                ambient[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.005f; // ~ -51 dBFS RMS
            }

            completed = calibrator.ProcessCalibrationFrame(ambient);
        }

        Assert.True(completed);
        Assert.False(calibrator.IsCalibrating);
        Assert.InRange(calibrator.NoiseFloorDb, -56f, -45f);
        Assert.InRange(calibrator.NoiseGateDb, calibrator.NoiseFloorDb + 7.5f, calibrator.NoiseFloorDb + 8.5f);

        Assert.False(calibrator.IsAboveGate(ambient));
        Assert.False(calibrator.ApplyNoiseGate(ambient));
        Assert.All(ambient, s => Assert.Equal(0f, s));

        var synth = new GuitarSignalSynthesizer();
        float[] pluck = synth.SynthesizeNote(110.0, 0.25, 0.7, new GuitarSynthOptions { SampleRate = SampleRate });
        Assert.True(calibrator.IsAboveGate(pluck.AsSpan(1024, 1024)));
    }

    [Fact]
    public void YinPitchDetector_ShouldDetectOpenStringsAndUpToFret15WithinOneAndHalfCents()
    {
        var synth = new GuitarSignalSynthesizer();
        var yin = new YinPitchDetector();
        var opts = new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            NoiseLevel = 0.001f,
            Seed = 99
        };

        // Test open strings (fret 0), mid-neck (frets 5, 7, 12), and high fret 15 on all 6 strings
        int[] testFrets = [0, 5, 7, 12, 15];

        for (int s = 0; s < 6; s++)
        {
            foreach (int fret in testFrets)
            {
                double expectedHz = GuitarNoteFrequencies.FretToFrequency(s, fret);
                int expectedMidi = GuitarNoteFrequencies.StandardTuningMidi[s] + fret;

                float[] signal = synth.SynthesizeNote(expectedHz, durationSeconds: 0.25, amplitude: 0.85, opts);
                // Skip attack transient (first 25ms = 1200 samples), analyze 4096-sample window
                ReadOnlySpan<float> window = signal.AsSpan(1200, 4096);
                PitchDetectionResult result = yin.Detect(window, SampleRate);

                Assert.True(result.HasPitch, $"Failed to detect pitch for string {s + 1} fret {fret} ({expectedHz:F2} Hz).");
                Assert.Equal(expectedMidi, result.MidiNote);
                Assert.True(result.Confidence >= 0.85f, $"Low confidence {result.Confidence:F3} at {expectedHz:F2} Hz.");

                double errorCents = 1200.0 * Math.Log2(result.FrequencyHz / expectedHz);
                Assert.True(Math.Abs(errorCents) < 1.5,
                    $"String {6 - s} fret {fret} ({expectedHz:F2} Hz): detected {result.FrequencyHz:F3} Hz, error = {errorCents:F3} cents (>= 1.5).");
            }
        }
    }

    [Fact]
    public void YinPitchDetector_ShouldDetectUpperRangeNear1100HzAndRejectSilence()
    {
        var synth = new GuitarSignalSynthesizer();
        var yin = new YinPitchDetector();

        double highHz = 1108.73; // C#6 inside 60..1200 Hz band
        float[] highSignal = synth.SynthesizeNote(highHz, 0.2, 0.8, new GuitarSynthOptions { SampleRate = SampleRate });
        PitchDetectionResult highRes = yin.Detect(highSignal.AsSpan(1000, 2048), SampleRate);

        Assert.True(highRes.HasPitch);
        double errorCents = Math.Abs(1200.0 * Math.Log2(highRes.FrequencyHz / highHz));
        Assert.True(errorCents < 1.5, $"High frequency error was {errorCents:F3} cents.");

        float[] silence = new float[2048];
        PitchDetectionResult silentRes = yin.Detect(silence, SampleRate);
        Assert.False(silentRes.HasPitch);
        Assert.Equal(0f, silentRes.Confidence);
    }

    [Fact]
    public void YinPitchDetector_ShouldProcessWindowInUnderTwoMilliseconds()
    {
        var synth = new GuitarSignalSynthesizer();
        var yin = new YinPitchDetector();
        float[] signal = synth.SynthesizeNote(82.406889, 0.25, 0.8, new GuitarSynthOptions { SampleRate = SampleRate });
        ReadOnlySpan<float> window = signal.AsSpan(1200, 2048);

        // JIT warmup
        for (int i = 0; i < 10; i++)
        {
            _ = yin.Detect(window, SampleRate);
        }

        const int iterations = 100;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            PitchDetectionResult r = yin.Detect(window, SampleRate);
            Assert.True(r.HasPitch);
        }

        sw.Stop();
        double msPerWindow = sw.Elapsed.TotalMilliseconds / iterations;
        Assert.True(msPerWindow < 2.0, $"YIN took {msPerWindow:F3} ms/window (limit < 2.0 ms).");
    }

    [Fact]
    public void SpectralFluxOnsetDetector_ShouldIgnoreSustainTailAndSeparateReOnsetsOfSameNote()
    {
        var synth = new GuitarSignalSynthesizer();
        var detector = new SpectralFluxOnsetDetector(fftSize: 1024, hopSize: 512);
        var opts = new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            AttackMs = 6.0,
            DecayMs = 150.0,
            SustainLevel = 0.55,
            StringDampingRate = 2.0,
            NoiseLevel = 0.001f
        };

        // 1.5s composite timeline: silence (100ms) -> pluck E2 (500ms) -> re-pluck E2 (500ms) -> decay (400ms)
        float[] timeline = new float[(int)(1.5 * SampleRate)];
        float[] firstPluck = synth.SynthesizeNote(82.406889, 0.9, 0.75, opts);
        float[] secondPluck = synth.SynthesizeNote(82.406889, 0.65, 0.85, opts);

        int firstStart = (int)(0.10 * SampleRate);
        int secondStart = (int)(0.65 * SampleRate); // 550ms later, while first E2 is still decaying

        for (int i = 0; i < firstPluck.Length && firstStart + i < timeline.Length; i++)
        {
            timeline[firstStart + i] += firstPluck[i];
        }

        for (int i = 0; i < secondPluck.Length && secondStart + i < timeline.Length; i++)
        {
            timeline[secondStart + i] = Math.Clamp(timeline[secondStart + i] + secondPluck[i], -1f, 1f);
        }

        var detectedOnsetPositions = new List<long>();
        const int chunkSize = 512;
        for (int offset = 0; offset + chunkSize <= timeline.Length; offset += chunkSize)
        {
            OnsetDetectionResult res = detector.ProcessFrame(
                timeline.AsSpan(offset, chunkSize),
                SampleRate,
                frameStartSample: offset);

            if (res.IsOnset)
            {
                detectedOnsetPositions.Add(res.OnsetSamplePosition);
            }
        }

        Assert.Equal(2, detectedOnsetPositions.Count);
        Assert.InRange(detectedOnsetPositions[0], firstStart - 512, firstStart + 1536);
        Assert.InRange(detectedOnsetPositions[1], secondStart - 512, secondStart + 1536);
    }

    [Fact]
    public void MetronomeBlankingWindow_ShouldSuppressOnsetsWithinPlusMinus25MsOfBeatTimestamp()
    {
        var blanking = new MetronomeBlankingWindow(halfWindowMs: 25.0);
        var detector = new SpectralFluxOnsetDetector(fftSize: 1024, hopSize: 512, blankingWindow: blanking);
        var synth = new GuitarSignalSynthesizer();

        long beatSample = 4800; // 100ms
        blanking.RecordBeat(beatSample, SampleRate);

        // Verify timestamp helper API too
        blanking.RecordBeatTimestamp(TimeSpan.FromMilliseconds(500));
        Assert.True(blanking.IsBlanked(TimeSpan.FromMilliseconds(482), TimeSpan.FromMilliseconds(10)));
        Assert.True(blanking.IsBlanked(TimeSpan.FromMilliseconds(520), TimeSpan.FromMilliseconds(10)));
        Assert.False(blanking.IsBlanked(TimeSpan.FromMilliseconds(540), TimeSpan.FromMilliseconds(10)));

        // Inject short click right at beatSample (inside ±25ms blanking window, decays smoothly to 0)
        float[] buffer = new float[24000];
        float[] clickPluck = synth.SynthesizeNote(329.63, 0.045, 0.85, new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            DecayMs = 15.0,
            ReleaseMs = 15.0
        });
        clickPluck.AsSpan().CopyTo(buffer.AsSpan((int)beatSample));

        // Inject real guitar strum well outside ±25ms (at sample 12000 = 250ms, 150ms away from beat)
        int realStart = 12000;
        float[] realPluck = synth.SynthesizeNote(196.00, 0.2, 0.85, new GuitarSynthOptions { SampleRate = SampleRate });
        realPluck.AsSpan(0, Math.Min(realPluck.Length, buffer.Length - realStart)).CopyTo(buffer.AsSpan(realStart));

        bool sawBlankedSuppression = false;
        var triggered = new List<long>();
        for (int pos = 0; pos + 512 <= buffer.Length; pos += 512)
        {
            OnsetDetectionResult r = detector.ProcessFrame(buffer.AsSpan(pos, 512), SampleRate, pos);
            if (r.SuppressedByBlanking)
            {
                sawBlankedSuppression = true;
            }

            if (r.IsOnset)
            {
                triggered.Add(r.OnsetSamplePosition);
            }
        }

        Assert.True(sawBlankedSuppression, "Expected onset near beat timestamp to be suppressed by ±25ms blanking window.");
        Assert.Single(triggered);
        Assert.InRange(triggered[0], realStart - 512, realStart + 1536);
    }
}
