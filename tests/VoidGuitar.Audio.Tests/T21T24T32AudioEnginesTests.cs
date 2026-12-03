namespace VoidGuitar.Audio.Tests;

public class T21T24T32AudioEnginesTests
{
    private const int SampleRate = 48000;

    [Fact]
    public void GuitarTunerEngine_ShouldDetectStandardDropDAndHalfStepDownStringsAndDirections()
    {
        var synth = new GuitarSignalSynthesizer();
        var yin = new YinPitchDetector();
        var tuner = new GuitarTunerEngine(GuitarTunerTuning.Standard);
        var opts = new GuitarSynthOptions { SampleRate = SampleRate };

        // Standard tuning: all 6 strings in tune (< 3 cents)
        for (int s = 0; s < 6; s++)
        {
            int expectedStringNumber = 6 - s;
            double hz = GuitarTunerTuning.Standard.StringFrequenciesHzLowToHigh[s];
            float[] signal = synth.SynthesizeNote(hz, 0.2, 0.85, opts);
            GuitarTunerReading reading = tuner.DetectFromSamples(signal.AsSpan(1200, 4096), SampleRate, yin);

            Assert.True(reading.HasSignal);
            Assert.Equal(expectedStringNumber, reading.TargetStringNumber);
            Assert.True(reading.IsInTune);
            Assert.Equal(TunerDirection.InTune, reading.Direction);
            Assert.InRange(reading.CentsOffset, -3.0f, 3.0f);
        }

        // Sharp (+18 cents) and Flat (-22 cents) detection
        double a2 = 110.0;
        double sharpA2 = a2 * Math.Pow(2.0, 18.0 / 1200.0);
        float[] sharpSig = synth.SynthesizeNote(sharpA2, 0.2, 0.85, opts);
        GuitarTunerReading sharpReading = tuner.DetectFromSamples(sharpSig.AsSpan(1200, 4096), SampleRate, yin);
        Assert.Equal(5, sharpReading.TargetStringNumber);
        Assert.False(sharpReading.IsInTune);
        Assert.Equal(TunerDirection.Sharp, sharpReading.Direction);
        Assert.InRange(sharpReading.CentsOffset, 16.0f, 20.0f);

        double flatA2 = a2 * Math.Pow(2.0, -22.0 / 1200.0);
        float[] flatSig = synth.SynthesizeNote(flatA2, 0.2, 0.85, opts);
        GuitarTunerReading flatReading = tuner.DetectFromSamples(flatSig.AsSpan(1200, 4096), SampleRate, yin);
        Assert.Equal(5, flatReading.TargetStringNumber);
        Assert.False(flatReading.IsInTune);
        Assert.Equal(TunerDirection.Flat, flatReading.Direction);
        Assert.InRange(flatReading.CentsOffset, -24.0f, -20.0f);

        // Drop D tuning (6th string = D2 = 73.42 Hz)
        tuner.Tuning = GuitarTunerTuning.DropD;
        double d2 = GuitarNoteFrequencies.MidiToFrequency(38);
        float[] d2Sig = synth.SynthesizeNote(d2, 0.2, 0.85, opts);
        GuitarTunerReading dropDReading = tuner.DetectFromSamples(d2Sig.AsSpan(1200, 4096), SampleRate, yin);
        Assert.Equal(6, dropDReading.TargetStringNumber);
        Assert.True(dropDReading.IsInTune);

        // Half-Step Down tuning (6th string = Eb2 = 77.78 Hz)
        tuner.Tuning = GuitarTunerTuning.HalfStepDown;
        double eb2 = GuitarNoteFrequencies.MidiToFrequency(39);
        float[] eb2Sig = synth.SynthesizeNote(eb2, 0.2, 0.85, opts);
        GuitarTunerReading ebReading = tuner.DetectFromSamples(eb2Sig.AsSpan(1200, 4096), SampleRate, yin);
        Assert.Equal(6, ebReading.TargetStringNumber);
        Assert.True(ebReading.IsInTune);
    }

    [Fact]
    public void GuitarTunerEngine_ShouldSupportManualStringLockAndReferenceTonePreview()
    {
        var synth = new GuitarSignalSynthesizer();
        var yin = new YinPitchDetector();
        var tuner = new GuitarTunerEngine(GuitarTunerTuning.Standard)
        {
            LockedStringNumber = 5 // Lock onto A2 (110 Hz)
        };

        // Play note 120 cents flat from A2 (G#2 = 103.83 Hz) -> clamped CentsOffset = -50, RawCentsDeviation ~ -120
        double gSharp2 = 110.0 * Math.Pow(2.0, -120.0 / 1200.0);
        float[] sig = synth.SynthesizeNote(gSharp2, 0.2, 0.85, new GuitarSynthOptions { SampleRate = SampleRate });
        GuitarTunerReading lockedReading = tuner.DetectFromSamples(sig.AsSpan(1200, 4096), SampleRate, yin);

        Assert.Equal(5, lockedReading.TargetStringNumber);
        Assert.False(lockedReading.IsInTune);
        Assert.Equal(TunerDirection.Flat, lockedReading.Direction);
        Assert.Equal(-50f, lockedReading.CentsOffset);
        Assert.InRange(lockedReading.RawCentsDeviation, -122f, -118f);

        // Reference tone synthesis matches tuned string frequency
        var previewSynth = new ChordPreviewSynthesizer();
        float[] refTone = tuner.RenderReferenceTonePcm(3, previewSynth, SampleRate, durationSeconds: 0.6); // 3rd string = G3
        tuner.LockedStringNumber = 3;
        GuitarTunerReading refReading = tuner.DetectFromSamples(refTone.AsSpan(2400, 4096), SampleRate, yin);
        Assert.True(refReading.HasSignal);
        Assert.Equal(3, refReading.TargetStringNumber);
        Assert.True(refReading.IsInTune);
    }

    [Fact]
    public void GuitarTunerEngine_AutoMode_ShouldMatchDetunedStringsAcrossWideCentsOffset()
    {
        var synth = new GuitarSignalSynthesizer();
        var yin = new YinPitchDetector();
        var tuner = new GuitarTunerEngine(GuitarTunerTuning.Standard);
        var opts = new GuitarSynthOptions { SampleRate = SampleRate };

        // 6E detuned -120 cents (G#1/D#2 area ~76.88 Hz) -> still matches 6th string
        double e2Detuned = GuitarNoteFrequencies.MidiToFrequency(40) * Math.Pow(2.0, -120.0 / 1200.0);
        float[] e2Sig = synth.SynthesizeNote(e2Detuned, 0.2, 0.85, opts);
        GuitarTunerReading e2Reading = tuner.DetectFromSamples(e2Sig.AsSpan(1200, 4096), SampleRate, yin);
        Assert.True(e2Reading.HasSignal);
        Assert.Equal(6, e2Reading.TargetStringNumber);
        Assert.Equal(TunerDirection.Flat, e2Reading.Direction);
        Assert.Equal(-50f, e2Reading.CentsOffset);
        Assert.InRange(e2Reading.RawCentsDeviation, -123f, -117f);

        // 2B detuned +80 cents (~258.62 Hz) -> still matches 2nd string
        double b3Detuned = GuitarNoteFrequencies.MidiToFrequency(59) * Math.Pow(2.0, 80.0 / 1200.0);
        float[] b3Sig = synth.SynthesizeNote(b3Detuned, 0.2, 0.85, opts);
        GuitarTunerReading b3Reading = tuner.DetectFromSamples(b3Sig.AsSpan(1200, 4096), SampleRate, yin);
        Assert.True(b3Reading.HasSignal);
        Assert.Equal(2, b3Reading.TargetStringNumber);
        Assert.Equal(TunerDirection.Sharp, b3Reading.Direction);
        Assert.Equal(50f, b3Reading.CentsOffset);
        Assert.InRange(b3Reading.RawCentsDeviation, 77f, 83f);

        // Direct logarithmic cents distance checks for +-150..250 cents
        Assert.Equal(0, tuner.FindNearestStringIndex((float)(82.40689 * Math.Pow(2.0, -240.0 / 1200.0)))); // 6E -240c
        Assert.Equal(1, tuner.FindNearestStringIndex((float)(110.0 * Math.Pow(2.0, -180.0 / 1200.0))));    // 5A -180c
        Assert.Equal(2, tuner.FindNearestStringIndex((float)(146.8324 * Math.Pow(2.0, 160.0 / 1200.0))));  // 4D +160c
        Assert.Equal(4, tuner.FindNearestStringIndex((float)(246.9417 * Math.Pow(2.0, 150.0 / 1200.0))));  // 2B +150c
        Assert.Equal(5, tuner.FindNearestStringIndex((float)(329.6276 * Math.Pow(2.0, 240.0 / 1200.0))));  // 1e +240c
    }

    [Fact]
    public void ArpeggioChordChecker_ShouldVerifyCleanFBarreChordAndDetectWrongOrMutedString()
    {
        var synth = new GuitarSignalSynthesizer();
        var opts = new GuitarSynthOptions { SampleRate = SampleRate, StringDampingRate = 3.0 };

        // 1. Clean F barre chord arpeggio: [1, 3, 3, 2, 1, 1] -> F2, C3, F3, A3, C4, F4
        int[] fFrets = [1, 3, 3, 2, 1, 1];
        float[] cleanTimeline = BuildArpeggioTimeline(synth, fFrets, mutedStringIndex: -1, wrongFretIndex: -1, opts);
        var cleanChecker = ArpeggioChordChecker.FromChordFrets("F", fFrets);

        ArpeggioCheckState cleanState = PumpThroughChecker(cleanChecker, cleanTimeline);
        Assert.True(cleanState.IsComplete);
        Assert.True(cleanState.IsSuccess);
        Assert.Equal(6, cleanState.CleanCount);
        Assert.Equal(6, cleanState.ExpectedSoundingCount);
        Assert.All(cleanState.StringsLowToHigh, s => Assert.Equal(ArpeggioStringStatus.Clean, s.Status));

        // 2. Wrong fret on 3rd string (index 3: A3 fretted at fret 1 = G#3 instead of fret 2 = A3)
        float[] wrongFretTimeline = BuildArpeggioTimeline(synth, fFrets, mutedStringIndex: -1, wrongFretIndex: 3, opts);
        var wrongChecker = ArpeggioChordChecker.FromChordFrets("F", fFrets);

        ArpeggioCheckState wrongState = PumpThroughChecker(wrongChecker, wrongFretTimeline);
        Assert.True(wrongState.IsComplete);
        Assert.False(wrongState.IsSuccess);
        Assert.Equal(ArpeggioStringStatus.WrongNote, wrongState.StringsLowToHigh[3].Status);
        Assert.Equal(5, wrongState.CleanCount);

        // 3. Muted/dead thud on 2nd string (index 4: C4 poorly barre-pressed)
        float[] mutedStringTimeline = BuildArpeggioTimeline(synth, fFrets, mutedStringIndex: 4, wrongFretIndex: -1, opts);
        var mutedChecker = ArpeggioChordChecker.FromChordFrets("F", fFrets);

        ArpeggioCheckState mutedState = PumpThroughChecker(mutedChecker, mutedStringTimeline);
        Assert.True(mutedState.IsComplete);
        Assert.False(mutedState.IsSuccess);
        Assert.Equal(ArpeggioStringStatus.MutedOrMissing, mutedState.StringsLowToHigh[4].Status);
        Assert.Equal(5, mutedState.CleanCount);

        // 4. D chord skips muted 6th & 5th strings (NotExpected)
        int[] dFrets = [-1, -1, 0, 2, 3, 2];
        float[] dTimeline = BuildArpeggioTimeline(synth, dFrets, mutedStringIndex: -1, wrongFretIndex: -1, opts);
        var dChecker = ArpeggioChordChecker.FromChordFrets("D", dFrets);

        ArpeggioCheckState dState = PumpThroughChecker(dChecker, dTimeline);
        Assert.True(dState.IsComplete);
        Assert.True(dState.IsSuccess);
        Assert.Equal(4, dState.ExpectedSoundingCount);
        Assert.Equal(4, dState.CleanCount);
        Assert.Equal(ArpeggioStringStatus.NotExpected, dState.StringsLowToHigh[0].Status);
        Assert.Equal(ArpeggioStringStatus.NotExpected, dState.StringsLowToHigh[1].Status);
    }

    [Fact]
    public void MetronomeCoordinator_ShouldGuaranteeMutualExclusionBetweenStandaloneAndTablatureMetronome()
    {
        var metronome = new MetronomeEngine(new MetronomeOptions { Bpm = 100 });
        var coordinator = new MetronomeCoordinator(metronome);
        var modes = new List<MetronomeMode>();
        coordinator.ModeChanged += modes.Add;

        Assert.Equal(MetronomeMode.Standalone, coordinator.Mode);
        Assert.True(coordinator.TryStartStandalone(0));
        Assert.True(coordinator.IsStandaloneAudioActive);
        Assert.False(coordinator.IsTablatureMetronomeAudioActive);
        Assert.True(metronome.IsPlaying);

        // Starting tablature playback immediately halts standalone metronome audio
        coordinator.NotifyTablaturePlaybackStarted(enableTablatureMetronome: true);
        Assert.Equal(MetronomeMode.TablatureSynced, coordinator.Mode);
        Assert.False(metronome.IsPlaying);
        Assert.False(coordinator.IsStandaloneAudioActive);
        Assert.True(coordinator.IsTablatureMetronomeAudioActive);

        // Attempting to start standalone while tablature is active is blocked (never double-clicks!)
        Assert.False(coordinator.TryStartStandalone(0));
        Assert.False(metronome.IsPlaying);
        Assert.False(coordinator.IsStandaloneAudioActive);

        // Sync tempo and return to standalone
        coordinator.SyncTempoFromTablature(132.0, MetronomeTimeSignature.ThreeFour);
        coordinator.NotifyTablaturePlaybackStopped(resumeStandaloneIfPreviouslyActive: true);

        Assert.Equal(MetronomeMode.Standalone, coordinator.Mode);
        Assert.False(coordinator.IsTablatureMetronomeAudioActive);
        Assert.True(coordinator.IsStandaloneAudioActive);
        Assert.True(metronome.IsPlaying);
        Assert.Equal(132.0, metronome.CurrentBpm);
        Assert.Equal(MetronomeTimeSignature.ThreeFour, metronome.Options.TimeSignature);
        Assert.Equal([MetronomeMode.TablatureSynced, MetronomeMode.Standalone], modes);
    }

    [Fact]
    public async Task LiveAudioAnalysisSession_ShouldDriveTunerChordVerificationAndCalibrationEndToEnd()
    {
        var synth = new GuitarSignalSynthesizer();
        var input = new SimulatedAudioInputService(new SimulatedAudioInputOptions
        {
            DefaultSampleRate = SampleRate,
            FrameSize = 1024
        });
        var blanking = new MetronomeBlankingWindow(25.0);
        await using var session = new LiveAudioAnalysisSession(input, blanking, analysisFftSize: 8192, analysisHopSamples: 1024);

        var pitchEvents = new List<LivePitchReading>();
        var chordEvents = new List<LiveChordVerificationResult>();
        bool calibratedRaised = false;

        session.PitchDetected += pitchEvents.Add;
        session.ChordEvaluated += chordEvents.Add;
        session.NoiseFloorCalibrated += _ => calibratedRaised = true;

        await session.StartAsync(SampleRate);
        Assert.True(session.IsAttached);

        // 1. Noise floor calibration
        session.BeginNoiseFloorCalibration(durationSeconds: 0.15);
        var rng = new Random(17);
        float[] roomNoise = new float[8192];
        for (int i = 0; i < roomNoise.Length; i++)
        {
            roomNoise[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.002f;
        }

        input.EnqueueSamples(roomNoise);
        input.PumpAvailableFrames(1024);
        Assert.True(calibratedRaised);
        Assert.False(session.NoiseCalibrator.IsCalibrating);

        // 2. Tuner mode on E4 (329.63 Hz)
        session.Mode = AudioAnalysisMode.TunerOnly;
        float[] e4 = synth.SynthesizeNote(329.627557, 0.25, 0.85, new GuitarSynthOptions { SampleRate = SampleRate });
        input.EnqueueSamples(e4);
        input.PumpAvailableFrames(1024);

        Assert.Contains(pitchEvents, p => p.HasPitch && p.MidiNote == 64 && p.ProcessingTimeMs < 5.0);

        // 3. Chord verification mode on Am with sustain guard
        session.Mode = AudioAnalysisMode.ChordVerification;
        session.TargetChord = ChordRecognitionCatalog.Get("Am");
        session.VerificationMode = ChordVerificationMode.Strict;

        float[] amStrum = synth.SynthesizeChord("Am", 0.7, 0.85, new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            StrumStaggerMs = 15.0
        });
        input.EnqueueSamples(amStrum);
        input.PumpAvailableFrames(1024);

        var confirmed = chordEvents.Where(e => e.Recognition.Status == ChordRecognitionStatus.Confirmed).ToList();
        Assert.NotEmpty(confirmed);
        Assert.Equal(1, confirmed.Count(e => e.Recognition.IsFreshConfirmation));
        Assert.Contains(confirmed, e => e.Recognition.SustainGuardActive);
        Assert.Equal(12, confirmed[^1].ChromaSnapshot.Length);

        // 4. ArpeggioCheck mode on F chord
        int[] fFrets = [1, 3, 3, 2, 1, 1];
        float[] arpTimeline = BuildArpeggioTimeline(synth, fFrets, -1, -1, new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            StringDampingRate = 3.0
        });
        session.ArpeggioChecker = ArpeggioChordChecker.FromChordFrets("F", fFrets);
        session.Mode = AudioAnalysisMode.ArpeggioCheck;

        ArpeggioCheckState? lastArp = null;
        session.ArpeggioUpdated += st => lastArp = st;
        input.EnqueueSamples(arpTimeline);
        input.PumpAvailableFrames(512);

        Assert.NotNull(lastArp);
        Assert.True(lastArp!.IsComplete);
        Assert.True(lastArp.IsSuccess);
        Assert.Equal(6, lastArp.CleanCount);

        await session.StopAsync();
        Assert.False(session.IsAttached);
    }

    private static float[] BuildArpeggioTimeline(
        GuitarSignalSynthesizer synth,
        int[] fretsLowToHigh,
        int mutedStringIndex,
        int wrongFretIndex,
        GuitarSynthOptions opts)
    {
        const int stepSamples = (int)(0.32 * SampleRate); // 320ms per plucked string
        float[] timeline = new float[stepSamples * 6 + SampleRate / 2];
        var rng = new Random(404);

        int cursor = (int)(0.05 * SampleRate);
        for (int s = 0; s < 6; s++)
        {
            int fret = fretsLowToHigh[s];
            if (fret < 0)
            {
                continue;
            }

            if (s == mutedStringIndex)
            {
                // Percussive dead/muted thud (35ms decaying broadband burst with no sustained pitch)
                int thudLen = (int)(0.035 * SampleRate);
                for (int i = 0; i < thudLen; i++)
                {
                    float env = MathF.Exp(-i / (0.008f * SampleRate));
                    float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                    timeline[cursor + i] += noise * env * 0.65f;
                }
            }
            else
            {
                int playedFret = s == wrongFretIndex ? Math.Max(0, fret - 1) : fret;
                if (s == wrongFretIndex && playedFret == fret)
                {
                    playedFret = fret + 1;
                }

                double hz = GuitarNoteFrequencies.FretToFrequency(s, playedFret);
                float[] pluck = synth.SynthesizeNote(hz, durationSeconds: 0.28, amplitude: 0.85, opts);
                for (int i = 0; i < pluck.Length && cursor + i < timeline.Length; i++)
                {
                    timeline[cursor + i] = Math.Clamp(timeline[cursor + i] + pluck[i], -1f, 1f);
                }
            }

            cursor += stepSamples;
        }

        return timeline;
    }

    private static ArpeggioCheckState PumpThroughChecker(ArpeggioChordChecker checker, float[] timeline)
    {
        const int chunk = 512;
        ArpeggioCheckState state = checker.GetState();
        for (int pos = 0; pos + chunk <= timeline.Length; pos += chunk)
        {
            state = checker.ProcessFrame(timeline.AsSpan(pos, chunk), SampleRate, pos);
        }

        if (!state.IsComplete)
        {
            state = checker.FinalizeIncomplete();
        }

        return state;
    }
}
