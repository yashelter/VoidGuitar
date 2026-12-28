namespace VoidGuitar.Audio.Tests;

[Collection(nameof(DspZeroAllocationTestCollection))]
public class DspZeroAllocationTests
{
    private const int SampleRate = 48000;

    [Fact]
    public void HotLoopAudioOperations_ShouldAllocateZeroBytesAfterWarmup()
    {
        var synth = new GuitarSignalSynthesizer();
        float[] note = synth.SynthesizeNote(110.0, 0.3, 0.8, new GuitarSynthOptions { SampleRate = SampleRate });
        float[] chord = synth.SynthesizeChord("Am", 0.5, 0.8, new GuitarSynthOptions { SampleRate = SampleRate });

        var levelAnalyzer = new SignalLevelAnalyzer();
        var calibrator = new NoiseFloorCalibrator();
        var blanking = new MetronomeBlankingWindow();
        var onset = new SpectralFluxOnsetDetector(1024, 512, calibrator, blanking);
        var yin = new YinPitchDetector();
        var fft = FftProcessor.GetShared(8192);
        var chroma = new ChromaFeatureExtractor(8192);
        var recognizer = new ChordRecognitionEngine(8192);
        var target = ChordRecognitionCatalog.Get("Am");
        var metronome = new MetronomeEngine(new MetronomeOptions { Bpm = 120 }, blanking);
        var preview = new ChordPreviewSynthesizer();
        var mixer = new CompositeAudioOutputSource();
        mixer.AddSource(metronome);
        mixer.AddSource(preview);

        metronome.Start(0);
        preview.TriggerChord("Am", SampleRate, startSamplePosition: 0);
        preview.TriggerConfirmationChime(completeChord: true, SampleRate, startSamplePosition: 0);

        float[] magOut = new float[fft.SpectrumLength];
        float[] chromaOut = new float[12];
        float[] outBuf = new float[1024];

        var tuner = new GuitarTunerEngine(GuitarTunerTuning.Standard);
        var simInput = new SimulatedAudioInputService();
        var liveSession = new LiveAudioAnalysisSession(simInput, blanking, calibrator, analysisFftSize: 8192, analysisHopSamples: 1024)
        {
            Mode = AudioAnalysisMode.ChordVerification,
            TargetChord = target
        };

        // Warmup all pooled/cached structures and JIT (including full ProcessFrame ring fill)
        ReadOnlySpan<float> noteWin = note.AsSpan(1200, 2048);
        ReadOnlySpan<float> chordWin = chord.AsSpan(6000, 8192);
        _ = levelAnalyzer.Analyze(noteWin);
        _ = calibrator.IsAboveGate(noteWin);
        _ = onset.ProcessFrame(note.AsSpan(0, 1024), SampleRate, 0);
        PitchDetectionResult pitchSample = yin.Detect(noteWin, SampleRate);
        _ = tuner.ProcessPitch(pitchSample);
        fft.ComputeMagnitudeSpectrum(chordWin, magOut);
        _ = chroma.Extract(chordWin, SampleRate, chromaOut);
        _ = recognizer.EvaluateWindow(chordWin, SampleRate, target, ChordVerificationMode.Strict);
        for (int i = 0; i < 6; i++)
        {
            _ = recognizer.ProcessFrame(chord.AsSpan(4096 + i * 1024, 1024), SampleRate, target, ChordVerificationMode.Fast, 4096 + i * 1024);
            liveSession.ProcessFrame(chord.AsSpan(4096 + i * 1024, 1024), SampleRate, 4096 + i * 1024);
        }

        _ = mixer.RenderSamples(outBuf, 0, SampleRate);

        long b0 = GC.GetAllocatedBytesForCurrentThread();
        _ = levelAnalyzer.Analyze(noteWin);
        long allocLevel = GC.GetAllocatedBytesForCurrentThread() - b0;

        long b1 = GC.GetAllocatedBytesForCurrentThread();
        _ = calibrator.IsAboveGate(noteWin);
        long allocGate = GC.GetAllocatedBytesForCurrentThread() - b1;

        long b2 = GC.GetAllocatedBytesForCurrentThread();
        _ = onset.ProcessFrame(note.AsSpan(1024, 1024), SampleRate, 1024);
        long allocOnset = GC.GetAllocatedBytesForCurrentThread() - b2;

        long b3 = GC.GetAllocatedBytesForCurrentThread();
        _ = yin.Detect(noteWin, SampleRate);
        long allocYin = GC.GetAllocatedBytesForCurrentThread() - b3;

        long b4 = GC.GetAllocatedBytesForCurrentThread();
        fft.ComputeMagnitudeSpectrum(chordWin, magOut);
        long allocFft = GC.GetAllocatedBytesForCurrentThread() - b4;

        long b5 = GC.GetAllocatedBytesForCurrentThread();
        _ = chroma.Extract(chordWin, SampleRate, chromaOut);
        long allocChroma = GC.GetAllocatedBytesForCurrentThread() - b5;

        long b6 = GC.GetAllocatedBytesForCurrentThread();
        _ = recognizer.EvaluateWindow(chordWin, SampleRate, target, ChordVerificationMode.Strict);
        long allocEval = GC.GetAllocatedBytesForCurrentThread() - b6;

        long b7 = GC.GetAllocatedBytesForCurrentThread();
        _ = recognizer.ProcessFrame(chord.AsSpan(10240, 1024), SampleRate, target, ChordVerificationMode.Fast, 10240);
        long allocProc = GC.GetAllocatedBytesForCurrentThread() - b7;

        long b8 = GC.GetAllocatedBytesForCurrentThread();
        _ = mixer.RenderSamples(outBuf, 1024, SampleRate);
        long allocMix = GC.GetAllocatedBytesForCurrentThread() - b8;

        long b9 = GC.GetAllocatedBytesForCurrentThread();
        _ = tuner.ProcessPitch(pitchSample);
        long allocTuner = GC.GetAllocatedBytesForCurrentThread() - b9;

        long b10 = GC.GetAllocatedBytesForCurrentThread();
        liveSession.ProcessFrame(chord.AsSpan(10240, 1024), SampleRate, 10240);
        long allocSession = GC.GetAllocatedBytesForCurrentThread() - b10;

        Assert.True(allocLevel == 0, $"SignalLevelAnalyzer allocated {allocLevel} bytes.");
        Assert.True(allocGate == 0, $"NoiseFloorCalibrator allocated {allocGate} bytes.");
        Assert.True(allocOnset == 0, $"SpectralFluxOnsetDetector allocated {allocOnset} bytes.");
        Assert.True(allocYin == 0, $"YinPitchDetector allocated {allocYin} bytes.");
        Assert.True(allocFft == 0, $"FftProcessor allocated {allocFft} bytes.");
        Assert.True(allocChroma == 0, $"ChromaFeatureExtractor allocated {allocChroma} bytes.");
        Assert.True(allocEval == 0, $"ChordRecognitionEngine.EvaluateWindow allocated {allocEval} bytes.");
        Assert.True(allocProc == 0, $"ChordRecognitionEngine.ProcessFrame allocated {allocProc} bytes.");
        Assert.True(allocMix == 0, $"CompositeAudioOutputSource (Metronome+Preview) allocated {allocMix} bytes.");
        Assert.True(allocTuner == 0, $"GuitarTunerEngine.ProcessPitch allocated {allocTuner} bytes.");
        Assert.True(allocSession == 0, $"LiveAudioAnalysisSession.ProcessFrame allocated {allocSession} bytes.");
    }
}
