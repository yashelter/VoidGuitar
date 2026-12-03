namespace VoidGuitar.Audio.Tests;

public class T17MetronomeAndPreviewTests
{
    private const int SampleRate = 48000;

    [Theory]
    [InlineData(20.0, 48000)]
    [InlineData(60.0, 48000)]
    [InlineData(80.0, 48000)]
    [InlineData(100.0, 48000)]
    [InlineData(120.0, 48000)]
    [InlineData(150.0, 48000)]
    [InlineData(240.0, 48000)]
    [InlineData(260.0, 48000)]
    [InlineData(120.0, 44100)]
    public void MetronomeEngine_ShouldHaveZeroSamplesJitterAcrossBpms(double bpm, int sampleRate)
    {
        var metronome = new MetronomeEngine(new MetronomeOptions
        {
            Bpm = bpm,
            TimeSignature = MetronomeTimeSignature.FourFour,
            Subdivision = MetronomeSubdivision.Quarter,
            ClickSound = MetronomeClickSound.Woodblock
        });

        var beats = new List<MetronomeBeatEvent>();
        metronome.BeatTriggered += beats.Add;
        metronome.Start(anchorSamplePosition: 0);

        float[] buffer = new float[1024];
        int totalSamples = sampleRate * 10; // 10 seconds
        for (long pos = 0; pos < totalSamples; pos += buffer.Length)
        {
            metronome.RenderSamples(buffer, pos, sampleRate);
        }

        Assert.True(beats.Count >= 3);
        double expectedExactSamplesPerBeat = 60.0 * sampleRate / bpm;
        bool isExactInteger = Math.Abs(expectedExactSamplesPerBeat - Math.Round(expectedExactSamplesPerBeat)) < 1e-9;

        for (int i = 1; i < beats.Count; i++)
        {
            long delta = beats[i].SamplePosition - beats[i - 1].SamplePosition;
            if (isExactInteger)
            {
                Assert.Equal((long)Math.Round(expectedExactSamplesPerBeat), delta);
            }
            else
            {
                long idealPos = (long)Math.Round(i * expectedExactSamplesPerBeat);
                Assert.Equal(idealPos, beats[i].SamplePosition);
            }
        }
    }

    [Theory]
    [InlineData(2, 4)]
    [InlineData(3, 4)]
    [InlineData(4, 4)]
    [InlineData(5, 4)]
    [InlineData(6, 8)]
    [InlineData(7, 8)]
    public void MetronomeEngine_ShouldSupportAllTimeSignaturesSubdivisionsAndCountIn(int beatsPerBar, int beatUnit)
    {
        var sig = new MetronomeTimeSignature(beatsPerBar, beatUnit);
        var metronome = new MetronomeEngine(new MetronomeOptions
        {
            Bpm = 120,
            TimeSignature = sig,
            Subdivision = MetronomeSubdivision.Eighth,
            CountInBars = 1,
            AccentFirstBeat = true
        });

        var events = new List<MetronomeBeatEvent>();
        metronome.BeatTriggered += events.Add;
        metronome.Start(0);

        float[] buf = new float[512];
        // Render 3 full bars at 120 BPM (0.5s/beat * beatsPerBar * 3)
        long totalSamples = (long)(3.0 * beatsPerBar * 0.5 * SampleRate) + 512;
        for (long pos = 0; pos < totalSamples; pos += buf.Length)
        {
            metronome.RenderSamples(buf, pos, SampleRate);
        }

        int stepsPerBar = beatsPerBar * 2;
        Assert.True(events.Count >= stepsPerBar * 3);

        // Bar 0 is count-in (BarNumber == -1)
        for (int i = 0; i < stepsPerBar; i++)
        {
            Assert.True(events[i].IsCountIn);
            Assert.Equal(-1, events[i].BarNumber);
            Assert.Equal((i / 2) + 1, events[i].BeatInBar);
            Assert.Equal(i % 2, events[i].SubdivisionIndex);
            Assert.Equal(i == 0, events[i].IsAccent);
        }

        // First real bar (BarNumber == 1)
        for (int i = 0; i < stepsPerBar; i++)
        {
            MetronomeBeatEvent evt = events[stepsPerBar + i];
            Assert.False(evt.IsCountIn);
            Assert.Equal(1, evt.BarNumber);
            Assert.Equal((i / 2) + 1, evt.BeatInBar);
        }
    }

    [Fact]
    public void MetronomeEngine_ShouldStepBpmWithSpeedTrainerAndSilenceAudioInMutedBars()
    {
        var blanking = new MetronomeBlankingWindow(25.0);
        var metronome = new MetronomeEngine(new MetronomeOptions
        {
            Bpm = 120,
            TimeSignature = MetronomeTimeSignature.FourFour,
            Subdivision = MetronomeSubdivision.Quarter,
            CountInBars = 1,
            SpeedTrainer = new SpeedTrainerOptions
            {
                Enabled = true,
                StartBpm = 120,
                TargetBpm = 140,
                BpmStep = 10,
                BarsPerStep = 2
            },
            MutedBars = new MutedBarsOptions
            {
                Enabled = true,
                PlayBars = 1,
                MuteBars = 1
            }
        }, blanking);

        var events = new List<MetronomeBeatEvent>();
        metronome.BeatTriggered += events.Add;
        metronome.Start(0);

        // Render 15 seconds (~30+ beats across count-in + 5 bars)
        float[] pcm = new float[SampleRate * 14];
        const int block = 1024;
        for (int pos = 0; pos + block <= pcm.Length; pos += block)
        {
            metronome.RenderSamples(pcm.AsSpan(pos, block), pos, SampleRate);
        }

        // Bar -1 (count-in): 120 BPM, audible
        // Bar 1 (play): 120 BPM, audible
        // Bar 2 (mute): 120 BPM, silent audio (IsMuted == true), then steps to 130 BPM
        // Bar 3 (play): 130 BPM, audible
        // Bar 4 (mute): 130 BPM, silent audio, then steps to 140 BPM
        var bar1 = events.Where(e => e.BarNumber == 1).ToList();
        var bar2 = events.Where(e => e.BarNumber == 2).ToList();
        var bar3 = events.Where(e => e.BarNumber == 3).ToList();
        var bar5 = events.Where(e => e.BarNumber == 5).ToList();

        Assert.Equal(4, bar1.Count);
        Assert.All(bar1, e => Assert.False(e.IsMuted));
        Assert.All(bar1, e => Assert.Equal(120.0, e.CurrentBpm));

        Assert.Equal(4, bar2.Count);
        Assert.All(bar2, e => Assert.True(e.IsMuted));
        // Verify PCM around bar 2 beats is completely silent
        foreach (MetronomeBeatEvent mutedBeat in bar2)
        {
            long start = mutedBeat.SamplePosition;
            float maxAmp = 0f;
            for (long s = start; s < start + 1500 && s < pcm.Length; s++)
            {
                maxAmp = Math.Max(maxAmp, MathF.Abs(pcm[s]));
            }

            Assert.Equal(0f, maxAmp);
        }

        // Verify bar 1 had audible click waveform
        float bar1Peak = 0f;
        for (long s = bar1[0].SamplePosition; s < bar1[0].SamplePosition + 1500; s++)
        {
            bar1Peak = Math.Max(bar1Peak, MathF.Abs(pcm[s]));
        }

        Assert.True(bar1Peak > 0.2f);
        Assert.True(blanking.IsBlanked(bar1[0].SamplePosition, 256, SampleRate));

        Assert.Equal(4, bar3.Count);
        Assert.All(bar3, e => Assert.Equal(130.0, e.CurrentBpm));
        Assert.All(bar5, e => Assert.Equal(140.0, e.CurrentBpm));
    }

    [Theory]
    [InlineData(MetronomeClickSound.Woodblock)]
    [InlineData(MetronomeClickSound.DigitalClick)]
    [InlineData(MetronomeClickSound.Cowbell)]
    [InlineData(MetronomeClickSound.SoftBeep)]
    public void MetronomeEngine_ShouldRenderAllFourClickSoundsWithVolumeScaling(MetronomeClickSound sound)
    {
        var loud = new MetronomeEngine(new MetronomeOptions { Bpm = 120, ClickSound = sound, Volume = 1.0f });
        var quiet = new MetronomeEngine(new MetronomeOptions { Bpm = 120, ClickSound = sound, Volume = 0.25f });

        loud.Start(0);
        quiet.Start(0);

        float[] loudBuf = new float[2048];
        float[] quietBuf = new float[2048];
        loud.RenderSamples(loudBuf, 0, SampleRate);
        quiet.RenderSamples(quietBuf, 0, SampleRate);

        float loudPeak = loudBuf.Max(MathF.Abs);
        float quietPeak = quietBuf.Max(MathF.Abs);

        Assert.True(loudPeak is > 0.2f and <= 1.0f);
        Assert.InRange(quietPeak, loudPeak * 0.24f, loudPeak * 0.26f);
    }

    [Theory]
    [InlineData(60.0, 5)]
    [InlineData(92.5, 6)]
    [InlineData(120.0, 8)]
    [InlineData(175.0, 4)]
    public void TapTempoCalculator_ShouldComputeAccurateBpmAndResetAfterPause(double targetBpm, int taps)
    {
        var calc = new TapTempoCalculator(maxTaps: 8);
        double intervalSec = 60.0 / targetBpm;

        TimeSpan t = TimeSpan.FromSeconds(10.0);
        for (int i = 0; i < taps; i++)
        {
            calc.RecordTap(t);
            t += TimeSpan.FromSeconds(intervalSec);
        }

        Assert.NotNull(calc.CurrentBpm);
        Assert.InRange(calc.CurrentBpm!.Value, targetBpm - 0.05, targetBpm + 0.05);

        // Long pause > 3.2s resets previous tap sequence
        t += TimeSpan.FromSeconds(4.0);
        double? afterPause = calc.RecordTap(t);
        Assert.Null(afterPause);
        Assert.Equal(1, calc.TapCount);
    }

    [Fact]
    public void ChordPreviewSynthesizer_ShouldSynthesizeTunedKarplusStrongNoteAndChordStreams()
    {
        var synth = new ChordPreviewSynthesizer { StrumStaggerMs = 20.0 };
        var yin = new YinPitchDetector();

        // Single note A3 (220 Hz) via Karplus-Strong
        float[] a3 = synth.RenderNotePcm(220.0, SampleRate, durationSeconds: 0.8);
        PitchDetectionResult pitch = yin.Detect(a3.AsSpan(2400, 4096), SampleRate);
        Assert.True(pitch.HasPitch);
        Assert.Equal(57, pitch.MidiNote); // A3
        double centsError = Math.Abs(1200.0 * Math.Log2(pitch.FrequencyHz / 220.0));
        Assert.True(centsError < 3.0, $"Karplus-Strong A3 pitch error {centsError:F2} cents.");

        // Streaming Am chord through IAudioOutputSource + ChordRecognitionEngine verification
        synth.TriggerChord("Am", SampleRate, startSamplePosition: 0);
        Assert.True(synth.IsActive);

        float[] streamedChord = new float[SampleRate]; // 1 second
        const int blockSize = 1024;
        for (int pos = 0; pos + blockSize <= streamedChord.Length; pos += blockSize)
        {
            synth.RenderSamples(streamedChord.AsSpan(pos, blockSize), pos, SampleRate);
        }

        // Verify strum stagger and chord recognition on Karplus-Strong output
        var recognizer = new ChordRecognitionEngine(fftSize: 8192);
        ChordRecognitionResult rec = recognizer.EvaluateWindow(
            streamedChord.AsSpan((int)(0.18 * SampleRate), 8192),
            SampleRate,
            ChordRecognitionCatalog.Get("Am"),
            ChordVerificationMode.Strict);

        Assert.Equal(ChordRecognitionStatus.Confirmed, rec.Status);
        Assert.Equal("Am", rec.RecognizedChordName);
    }

    [Theory]
    [InlineData(MetronomeSubdivision.Quarter, 1)]
    [InlineData(MetronomeSubdivision.Eighth, 2)]
    [InlineData(MetronomeSubdivision.Triplet, 3)]
    [InlineData(MetronomeSubdivision.Sixteenth, 4)]
    public void MetronomeEngine_ShouldEmitAllSubdivisionsAndTwoBarCountInAndDescendingSpeedTrainer(
        MetronomeSubdivision subdivision,
        int expectedSubStepsPerBeat)
    {
        var metronome = new MetronomeEngine(new MetronomeOptions
        {
            Bpm = 140,
            TimeSignature = MetronomeTimeSignature.FourFour,
            Subdivision = subdivision,
            CountInBars = 2,
            SpeedTrainer = new SpeedTrainerOptions
            {
                Enabled = true,
                StartBpm = 140,
                TargetBpm = 120,
                BpmStep = 10,
                BarsPerStep = 1
            }
        });

        var events = new List<MetronomeBeatEvent>();
        metronome.BeatTriggered += events.Add;
        metronome.Start(0);

        float[] buf = new float[1024];
        for (long pos = 0; pos < SampleRate * 12; pos += buf.Length)
        {
            metronome.RenderSamples(buf, pos, SampleRate);
        }

        int stepsPerBar = 4 * expectedSubStepsPerBeat;
        Assert.True(events.Count >= stepsPerBar * 5);

        // First 2 bars are count-in (-2, -1) at 140 BPM
        Assert.Equal(-2, events[0].BarNumber);
        Assert.True(events[0].IsCountIn);
        Assert.Equal(-1, events[stepsPerBar].BarNumber);
        Assert.True(events[stepsPerBar].IsCountIn);

        // Bar 1 plays at 140, Bar 2 steps down to 130, Bar 3 steps down to 120 and clamps
        var bar1 = events.Where(e => e.BarNumber == 1).ToList();
        var bar2 = events.Where(e => e.BarNumber == 2).ToList();
        var bar3 = events.Where(e => e.BarNumber == 3).ToList();
        var bar4 = events.Where(e => e.BarNumber == 4).ToList();

        Assert.Equal(stepsPerBar, bar1.Count);
        Assert.All(bar1, e => Assert.Equal(140.0, e.CurrentBpm));
        Assert.All(bar2, e => Assert.Equal(130.0, e.CurrentBpm));
        Assert.All(bar3, e => Assert.Equal(120.0, e.CurrentBpm));
        Assert.All(bar4, e => Assert.Equal(120.0, e.CurrentBpm));
    }
}
