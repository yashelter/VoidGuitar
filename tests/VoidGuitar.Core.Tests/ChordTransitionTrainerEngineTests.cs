using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Tests;

public class ChordTransitionTrainerEngineTests
{
    private static readonly Guid TestUserId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Fact]
    public void AdaptivePairs_SkipDuplicateTargetsAndRestoreActualSamples()
    {
        ChordTransitionTrainerOptions options = new() { UserId = TestUserId, Mode = TransitionTrainerMode.Adaptive };
        ChordTransitionTrainerEngine engine = new(options,
            [
                new ChordTransitionSkill { FromChordId = "Am", ToChordId = "C", MedianTransitionTimeMs = 900 },
                new ChordTransitionSkill { FromChordId = "C", ToChordId = "Am", MedianTransitionTimeMs = 500 }
            ],
            [new("Am", "C", 100), new("Am", "C", 900), new("Am", "C", 1200)]);
        for (int i = 0; i < 6; i++)
        {
            TransitionPromptState prompt = engine.GetPromptState();
            Assert.NotEqual(prompt.CurrentChord.Id, prompt.NextChord?.Id);
            engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 400, VerificationMethod.ManualConfirmation);
            if (i == 1)
            {
                Assert.Equal(650, engine.PairSkills[("AM", "C")].MedianTransitionTimeMs);
            }
        }
    }

    [Fact]
    public void SpecificPair_Alternating_IsolatesABFromBAAndExposesAnchors()
    {
        var engine = new ChordTransitionTrainerEngine(new ChordTransitionTrainerOptions
        {
            UserId = TestUserId,
            Mode = TransitionTrainerMode.SpecificPair,
            PairChordAId = "Am",
            PairChordBId = "C",
            PairDirection = PairDirectionMode.Alternating,
            DspWindowCompensationMs = 50.0
        });

        // Initial chord Am -> establish Am
        var p0 = engine.GetPromptState();
        Assert.Equal("Am", p0.CurrentChord.Id);
        Assert.False(p0.IsMeasuredTransition);

        var r0 = engine.ProcessDetection(TransitionDetectionStatus.Confirmed, rawElapsedMs: 500);
        Assert.True(r0.AdvancedToNextChord);
        Assert.False(r0.RecordedAsTransition);

        // Next target is C with anchor fingers from Am (middle on 4th string, index on 2nd string)
        Assert.Equal("Am", r0.PromptState.PreviousChord!.Id);
        Assert.Equal("C", r0.PromptState.CurrentChord.Id);
        Assert.True(r0.PromptState.IsMeasuredTransition);
        Assert.Equal(2, r0.PromptState.AnchorFingers.Count);

        // Am -> C takes 850 ms raw -> 800 ms compensated
        var r1 = engine.ProcessDetection(TransitionDetectionStatus.Confirmed, rawElapsedMs: 850);
        Assert.True(r1.RecordedAsTransition);
        Assert.Equal(800.0, r1.CompensatedTransitionTimeMs);
        Assert.Equal("Am", r1.UpdatedPairSkill!.FromChordId);
        Assert.Equal("C", r1.UpdatedPairSkill.ToChordId);

        // C -> Am takes 1550 ms raw -> 1500 ms compensated
        var r2 = engine.ProcessDetection(TransitionDetectionStatus.Confirmed, rawElapsedMs: 1550);
        Assert.True(r2.RecordedAsTransition);
        Assert.Equal(1500.0, r2.CompensatedTransitionTimeMs);

        // Verify strict directed separation
        var amToC = engine.PairSkills[("AM", "C")];
        var cToAm = engine.PairSkills[("C", "AM")];
        Assert.Equal(1, amToC.TotalAttempts);
        Assert.Equal(800.0, amToC.MedianTransitionTimeMs);
        Assert.Equal(1, cToAm.TotalAttempts);
        Assert.Equal(1500.0, cToAm.MedianTransitionTimeMs);
    }

    [Fact]
    public void SpecificPair_ForwardOnlyAndReverseOnly_RecordOnlyRequestedDirection()
    {
        var forwardEngine = new ChordTransitionTrainerEngine(new ChordTransitionTrainerOptions
        {
            UserId = TestUserId,
            Mode = TransitionTrainerMode.SpecificPair,
            PairChordAId = "G",
            PairChordBId = "D",
            PairDirection = PairDirectionMode.ForwardOnly,
            DspWindowCompensationMs = 0
        });

        forwardEngine.ProcessDetection(TransitionDetectionStatus.Confirmed, 400); // Establish G
        forwardEngine.ProcessDetection(TransitionDetectionStatus.Confirmed, 900); // G -> D recorded
        forwardEngine.ProcessDetection(TransitionDetectionStatus.Confirmed, 500); // Reset to G (NOT recorded as D -> G!)
        forwardEngine.ProcessDetection(TransitionDetectionStatus.Confirmed, 700); // G -> D recorded

        Assert.True(forwardEngine.PairSkills.ContainsKey(("G", "D")));
        Assert.False(forwardEngine.PairSkills.ContainsKey(("D", "G")));
        Assert.Equal(2, forwardEngine.PairSkills[("G", "D")].TotalAttempts);
        Assert.Equal(800.0, forwardEngine.PairSkills[("G", "D")].MedianTransitionTimeMs);

        var reverseEngine = new ChordTransitionTrainerEngine(new ChordTransitionTrainerOptions
        {
            UserId = TestUserId,
            Mode = TransitionTrainerMode.SpecificPair,
            PairChordAId = "G",
            PairChordBId = "D",
            PairDirection = PairDirectionMode.ReverseOnly,
            DspWindowCompensationMs = 0
        });

        reverseEngine.ProcessDetection(TransitionDetectionStatus.Confirmed, 400); // Establish D
        reverseEngine.ProcessDetection(TransitionDetectionStatus.Confirmed, 1100); // D -> G recorded
        Assert.True(reverseEngine.PairSkills.ContainsKey(("D", "G")));
        Assert.False(reverseEngine.PairSkills.ContainsKey(("G", "D")));
    }

    [Fact]
    public void DspCompensation_ClampsToZeroAndComputesTrueMedian()
    {
        var engine = new ChordTransitionTrainerEngine(new ChordTransitionTrainerOptions
        {
            UserId = TestUserId,
            Mode = TransitionTrainerMode.Sequence,
            SequenceChordIds = ["C", "G"],
            DspWindowCompensationMs = 46.0
        });

        engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 300); // Establish C
        var shortShot = engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 20); // 20 - 46 -> clamped 0
        Assert.Equal(0.0, shortShot.CompensatedTransitionTimeMs);

        // C -> G happens on every odd transition when alternating in 2-chord sequence [C, G]
        engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 546); // G -> C (500)
        engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 646); // C -> G (600)
        engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 546); // G -> C (500)
        engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 1046); // C -> G (1000)

        var cToG = engine.PairSkills[("C", "G")]; // Samples: [0, 600, 1000] -> Median = 600!
        Assert.Equal(3, cToG.SuccessfulAttempts);
        Assert.Equal(600.0, cToG.MedianTransitionTimeMs);
        Assert.Equal(600.0, cToG.BestTransitionTimeMs);
        TransitionEvaluationResult manual = engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 500, VerificationMethod.ManualConfirmation);
        Assert.Equal(500, manual.CompensatedTransitionTimeMs);
        Assert.Equal(1600.0 / 3.0, engine.GetPairAverageTransitionTimeMs("C", "G"), precision: 2);
    }

    [Fact]
    public void WrongChordAndLowConfidence_FollowSpec55WithoutFalsePenalties()
    {
        var engine = new ChordTransitionTrainerEngine(new ChordTransitionTrainerOptions
        {
            UserId = TestUserId,
            Mode = TransitionTrainerMode.Sequence,
            SequenceChordIds = ["Am", "Dm", "E"],
            DspWindowCompensationMs = 0
        });

        engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 500); // Establish Am -> target Dm
        var attemptsBeforeNeutral = engine.Session.TotalAttempts;

        // LowConfidence: stays on Dm, does NOT create or penalize pair skill
        var lowConf = engine.ProcessDetection(TransitionDetectionStatus.LowConfidence, 750, audioConfidence: 0.22);
        Assert.False(lowConf.AdvancedToNextChord);
        Assert.False(lowConf.RecordedAsTransition);
        Assert.True(lowConf.ShouldSuggestRetryOrManual);
        Assert.Equal("Dm", lowConf.PromptState.CurrentChord.Id);
        Assert.Empty(engine.PairSkills);
        Assert.Equal(attemptsBeforeNeutral, engine.Session.TotalAttempts);

        // NoSignal: stays on Dm, does NOT penalize
        var noSignal = engine.ProcessDetection(TransitionDetectionStatus.NoSignal, 900);
        Assert.False(noSignal.AdvancedToNextChord);
        Assert.Empty(engine.PairSkills);
        Assert.Equal(attemptsBeforeNeutral, engine.Session.TotalAttempts);

        // WrongChord: stays on Dm, offers hint, increments TotalAttempts without advancing
        var wrong = engine.ProcessDetection(TransitionDetectionStatus.WrongChord, 800);
        Assert.False(wrong.AdvancedToNextChord);
        Assert.True(wrong.ShouldOfferShapeHint);
        Assert.Equal("Dm", wrong.PromptState.CurrentChord.Id);
        Assert.Equal(1, engine.PairSkills[("AM", "DM")].TotalAttempts);
        Assert.Equal(0, engine.PairSkills[("AM", "DM")].SuccessfulAttempts);
    }

    [Fact]
    public void MetronomePaced_AutoAdjustsBpmWhenEnabledAndRespectsDisableToggle()
    {
        var engine = new ChordTransitionTrainerEngine(new ChordTransitionTrainerOptions
        {
            UserId = TestUserId,
            Mode = TransitionTrainerMode.MetronomePaced,
            SequenceChordIds = ["Em", "Am", "D", "G"],
            InitialBpm = 70,
            BpmStep = 5,
            AutoAdjustBpm = true,
            AutoApplySuggestedBpm = true,
            RhythmOnTimeToleranceMs = 100,
            DspWindowCompensationMs = 0
        });

        engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 400); // Establish Em

        // 4 consecutive clean on-time transitions -> increases BPM from 70 to 75
        for (var i = 0; i < 3; i++)
        {
            var res = engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 800, rhythmOffsetMs: 25);
            Assert.Equal(BpmAdjustmentDirection.None, res.BpmSuggestionDirection);
        }

        var fourth = engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 800, rhythmOffsetMs: -15);
        Assert.Equal(BpmAdjustmentDirection.Increase, fourth.BpmSuggestionDirection);
        Assert.Equal(75, fourth.SuggestedBpm);
        Assert.Equal(75, engine.CurrentBpm);

        // Disable auto-adjust -> mistakes/late hits no longer suggest changes
        engine.AutoAdjustBpm = false;
        var lateDisabled = engine.ProcessDetection(TransitionDetectionStatus.WrongChord, 1200, rhythmOffsetMs: 250);
        var lateDisabled2 = engine.ProcessDetection(TransitionDetectionStatus.WrongChord, 1200, rhythmOffsetMs: 250);
        Assert.Equal(BpmAdjustmentDirection.None, lateDisabled.BpmSuggestionDirection);
        Assert.Equal(BpmAdjustmentDirection.None, lateDisabled2.BpmSuggestionDirection);

        // Re-enable -> 2 struggles trigger decrease suggestion back down to 70
        engine.AutoAdjustBpm = true;
        engine.ProcessDetection(TransitionDetectionStatus.Confirmed, 900, rhythmOffsetMs: 180); // late (> 100ms tolerance)
        var slowDown = engine.ProcessDetection(TransitionDetectionStatus.WrongChord, 900);
        Assert.Equal(BpmAdjustmentDirection.Decrease, slowDown.BpmSuggestionDirection);
        Assert.Equal(70, slowDown.SuggestedBpm);
        Assert.Equal(70, engine.CurrentBpm);
    }

    [Fact]
    public void FreeAndAdaptiveModes_WorkAndPrioritizeSlowestWeakestPairs()
    {
        // Free mode supports dynamic queueing
        var freeEngine = new ChordTransitionTrainerEngine(new ChordTransitionTrainerOptions
        {
            UserId = TestUserId,
            Mode = TransitionTrainerMode.Free,
            SequenceChordIds = ["C", "G", "Am"]
        });
        freeEngine.QueueNextChordInFreeMode("F");
        Assert.Equal("F", freeEngine.GetPromptState().NextChord!.Id);
        freeEngine.ProcessDetection(TransitionDetectionStatus.Confirmed, 400);
        Assert.Equal("F", freeEngine.GetPromptState().CurrentChord.Id);

        // Adaptive mode picks slowest/highest-error directed pair first
        var existing = new List<ChordTransitionSkill>
        {
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                FromChordId = "C",
                ToChordId = "G",
                TotalAttempts = 10,
                SuccessfulAttempts = 10,
                MedianTransitionTimeMs = 450
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                FromChordId = "Am",
                ToChordId = "F",
                TotalAttempts = 8,
                SuccessfulAttempts = 3,
                MedianTransitionTimeMs = 1900
            }
        };

        var adaptiveEngine = new ChordTransitionTrainerEngine(
            new ChordTransitionTrainerOptions
            {
                UserId = TestUserId,
                Mode = TransitionTrainerMode.Adaptive
            },
            existing);

        var prompt = adaptiveEngine.GetPromptState();
        Assert.Equal("Am", prompt.CurrentChord.Id);
        Assert.Equal("F", prompt.NextChord!.Id);
    }
}
