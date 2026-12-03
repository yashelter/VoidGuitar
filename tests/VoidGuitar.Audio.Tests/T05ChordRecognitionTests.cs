namespace VoidGuitar.Audio.Tests;

public class T05ChordRecognitionTests
{
    private const int SampleRate = 48000;

    [Theory]
    [InlineData("C")]
    [InlineData("D")]
    [InlineData("Dm")]
    [InlineData("E")]
    [InlineData("Em")]
    [InlineData("F")]
    [InlineData("G")]
    [InlineData("A")]
    [InlineData("Am")]
    [InlineData("Bm")]
    [InlineData("G7")]
    [InlineData("Am7")]
    public void ChordRecognitionEngine_ShouldRecognize12NoisyChordsInFastAndStrictModes(string chordName)
    {
        var synth = new GuitarSignalSynthesizer();
        var engine = new ChordRecognitionEngine(fftSize: 8192);
        var opts = new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            StrumStaggerMs = 18.0,
            NoiseLevel = 0.012f,
            UseGaussianNoise = true,
            Seed = chordName.GetHashCode()
        };

        float[] signal = synth.SynthesizeChord(chordName, durationSeconds: 0.7, amplitude: 0.85, opts);
        // Analyze steady post-strum window (starting at 140ms, length 8192 samples)
        ReadOnlySpan<float> window = signal.AsSpan((int)(0.14 * SampleRate), 8192);
        ChordRecognitionTarget target = ChordRecognitionCatalog.Get(chordName);

        ChordRecognitionResult fastRes = engine.EvaluateWindow(window, SampleRate, target, ChordVerificationMode.Fast);
        Assert.True(fastRes.Status == ChordRecognitionStatus.Confirmed,
            $"{chordName} Fast failed: {fastRes.Status}, Reason={fastRes.Reason}, Recognized={fastRes.RecognizedChordName}, Bass={fastRes.DetectedBassPitchClass}, Conf={fastRes.Confidence:F3}");
        Assert.Equal(chordName, fastRes.RecognizedChordName);
        Assert.True(fastRes.Confidence >= 0.65f, $"{chordName} Fast confidence too low: {fastRes.Confidence:F3}");

        ChordRecognitionResult strictRes = engine.EvaluateWindow(window, SampleRate, target, ChordVerificationMode.Strict);
        Assert.True(strictRes.Status == ChordRecognitionStatus.Confirmed,
            $"{chordName} Strict failed: {strictRes.Status}, Reason={strictRes.Reason}, Recognized={strictRes.RecognizedChordName}, Bass={strictRes.DetectedBassPitchClass}, Conf={strictRes.Confidence:F3}");
        Assert.Equal(chordName, strictRes.RecognizedChordName);
        Assert.True(strictRes.Confidence >= 0.65f, $"{chordName} Strict confidence too low: {strictRes.Confidence:F3}");
    }

    [Theory]
    [InlineData("A", "Am")]
    [InlineData("Am", "A")]
    [InlineData("D", "Dm")]
    [InlineData("Dm", "D")]
    [InlineData("E", "Em")]
    [InlineData("Em", "E")]
    public void ChordRecognitionEngine_ShouldRejectMajorInsteadOfMinorAndViceVersa(
        string playedChord,
        string expectedChord)
    {
        var synth = new GuitarSignalSynthesizer();
        var engine = new ChordRecognitionEngine(fftSize: 8192);
        var opts = new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            StrumStaggerMs = 18.0,
            NoiseLevel = 0.008f,
            Seed = 55
        };

        float[] playedSignal = synth.SynthesizeChord(playedChord, 0.7, 0.85, opts);
        ReadOnlySpan<float> window = playedSignal.AsSpan((int)(0.14 * SampleRate), 8192);
        ChordRecognitionTarget expectedTarget = ChordRecognitionCatalog.Get(expectedChord);

        ChordRecognitionResult fastRes = engine.EvaluateWindow(window, SampleRate, expectedTarget, ChordVerificationMode.Fast);
        Assert.Equal(ChordRecognitionStatus.WrongChord, fastRes.Status);
        Assert.NotEqual(ChordRecognitionStatus.Confirmed, fastRes.Status);

        ChordRecognitionResult strictRes = engine.EvaluateWindow(window, SampleRate, expectedTarget, ChordVerificationMode.Strict);
        Assert.Equal(ChordRecognitionStatus.WrongChord, strictRes.Status);
    }

    [Fact]
    public void ChordRecognitionEngine_StrictModeShouldRejectMutedLowEStringRingingOnDChord()
    {
        var synth = new GuitarSignalSynthesizer();
        var engine = new ChordRecognitionEngine(fftSize: 8192);
        var opts = new GuitarSynthOptions { SampleRate = SampleRate, StrumStaggerMs = 16.0 };

        // Accidentally hit open E2 (fret 0 on 6th string) while fretting D major
        int[] dirtyDFrets = [0, -1, 0, 2, 3, 2];
        float[] dirtySignal = synth.SynthesizeChord(dirtyDFrets, 0.7, 0.85, opts);
        ReadOnlySpan<float> window = dirtySignal.AsSpan((int)(0.14 * SampleRate), 8192);

        ChordRecognitionTarget dTarget = ChordRecognitionCatalog.Get("D");
        ChordRecognitionResult strictRes = engine.EvaluateWindow(window, SampleRate, dTarget, ChordVerificationMode.Strict);
        Assert.Equal(ChordRecognitionStatus.WrongChord, strictRes.Status);
    }

    [Fact]
    public void ChordRecognitionEngine_ShouldReturnLowConfidenceInsteadOfWrongChordOnWeakOrNoisySignal()
    {
        var synth = new GuitarSignalSynthesizer();
        var engine = new ChordRecognitionEngine(fftSize: 8192);
        ChordRecognitionTarget target = ChordRecognitionCatalog.Get("Am");

        // Pure broadband noise above noise gate (-30 dBFS broadband noise)
        float[] pureNoise = new float[8192];
        var rng = new Random(777);
        for (int i = 0; i < pureNoise.Length; i++)
        {
            pureNoise[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.04f;
        }

        ChordRecognitionResult noiseResult = engine.EvaluateWindow(pureNoise, SampleRate, target, ChordVerificationMode.Fast);
        Assert.Equal(ChordRecognitionStatus.LowConfidence, noiseResult.Status);
        Assert.NotEqual(ChordRecognitionStatus.WrongChord, noiseResult.Status);

        // Very weak guitar buried in heavy noise (-21 dB time-domain SNR)
        float[] buriedSignal = synth.SynthesizeChord("C", 0.7, amplitude: 0.015, new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            NoiseLevel = 0.18f,
            UseGaussianNoise = true,
            Seed = 888
        });

        ChordRecognitionResult buriedResult = engine.EvaluateWindow(
            buriedSignal.AsSpan((int)(0.14 * SampleRate), 8192),
            SampleRate,
            target,
            ChordVerificationMode.Strict);

        Assert.Equal(ChordRecognitionStatus.LowConfidence, buriedResult.Status);
        Assert.NotEqual(ChordRecognitionStatus.WrongChord, buriedResult.Status);

        // Silence returns NoSignal
        float[] silence = new float[8192];
        ChordRecognitionResult silentResult = engine.EvaluateWindow(silence, SampleRate, target, ChordVerificationMode.Fast);
        Assert.Equal(ChordRecognitionStatus.NoSignal, silentResult.Status);
    }

    [Fact]
    public void ChordRecognitionEngine_StreamingProcessFrameShouldEngageSustainGuardAfterFirstConfirmation()
    {
        var synth = new GuitarSignalSynthesizer();
        var engine = new ChordRecognitionEngine(fftSize: 8192);
        ChordRecognitionTarget target = ChordRecognitionCatalog.Get("G");

        float[] strum = synth.SynthesizeChord("G", durationSeconds: 0.9, amplitude: 0.85, new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            StrumStaggerMs = 15.0
        });

        int freshConfirmCount = 0;
        int sustainGuardActiveCount = 0;

        const int frameSize = 1024;
        for (int pos = 0; pos + frameSize <= strum.Length; pos += frameSize)
        {
            ChordRecognitionResult res = engine.ProcessFrame(
                strum.AsSpan(pos, frameSize),
                SampleRate,
                target,
                ChordVerificationMode.Fast,
                frameStartSample: pos);

            if (res.Status == ChordRecognitionStatus.Confirmed)
            {
                if (res.IsFreshConfirmation)
                {
                    freshConfirmCount++;
                }

                if (res.SustainGuardActive)
                {
                    sustainGuardActiveCount++;
                }
            }
        }

        Assert.Equal(1, freshConfirmCount);
        Assert.True(sustainGuardActiveCount >= 1, "Expected sustain guard to stay active after initial confirmation.");
    }

    [Theory]
    [InlineData("C")]
    [InlineData("Am")]
    [InlineData("G")]
    [InlineData("Em")]
    [InlineData("F")]
    public void ChordRecognitionEngine_ShouldAlsoRecognizeChordsWith4096FftWindow(string chordName)
    {
        var synth = new GuitarSignalSynthesizer();
        var engine = new ChordRecognitionEngine(fftSize: 4096);
        float[] signal = synth.SynthesizeChord(chordName, 0.6, 0.85, new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            StrumStaggerMs = 15.0,
            NoiseLevel = 0.008f,
            Seed = 321
        });

        ChordRecognitionResult res = engine.EvaluateWindow(
            signal.AsSpan((int)(0.14 * SampleRate), 4096),
            SampleRate,
            ChordRecognitionCatalog.Get(chordName),
            ChordVerificationMode.Fast);

        Assert.Equal(ChordRecognitionStatus.Confirmed, res.Status);
        Assert.Equal(chordName, res.RecognizedChordName);
    }

    [Fact]
    public void ChordRecognitionEngine_StreamingShouldConfirmTargetSwitchAmToC()
    {
        var synth = new GuitarSignalSynthesizer();
        var engine = new ChordRecognitionEngine(fftSize: 8192);
        var opts = new GuitarSynthOptions { SampleRate = SampleRate, StrumStaggerMs = 15.0 };

        float[] amStrum = synth.SynthesizeChord("Am", 0.55, 0.85, opts);
        float[] cStrum = synth.SynthesizeChord("C", 0.55, 0.85, opts);

        ChordRecognitionTarget amTarget = ChordRecognitionCatalog.Get("Am");
        ChordRecognitionTarget cTarget = ChordRecognitionCatalog.Get("C");

        bool amConfirmed = false;
        const int frameSize = 1024;
        for (int pos = 0; pos + frameSize <= amStrum.Length; pos += frameSize)
        {
            ChordRecognitionResult r = engine.ProcessFrame(amStrum.AsSpan(pos, frameSize), SampleRate, amTarget, ChordVerificationMode.Fast, pos);
            if (r.Status == ChordRecognitionStatus.Confirmed && r.IsFreshConfirmation)
            {
                amConfirmed = true;
            }
        }

        bool cConfirmed = false;
        long offset = amStrum.Length;
        for (int pos = 0; pos + frameSize <= cStrum.Length; pos += frameSize)
        {
            ChordRecognitionResult r = engine.ProcessFrame(cStrum.AsSpan(pos, frameSize), SampleRate, cTarget, ChordVerificationMode.Fast, offset + pos);
            if (r.Status == ChordRecognitionStatus.Confirmed && r.IsFreshConfirmation)
            {
                cConfirmed = true;
            }
        }

        Assert.True(amConfirmed);
        Assert.True(cConfirmed);
    }
}
