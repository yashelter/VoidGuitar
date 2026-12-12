using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Tests;

public class TheoryTrainerEngineTests
{
    private static readonly Guid TestUserId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void ReplayedAttempts_RestoreCoverageAndPreserveCompletion()
    {
        const string TOPIC = "theory-stage-1";
        TheorySkill live = new() { TheoryTopicId = TOPIC, UserId = TestUserId };
        TheorySkill replay = new() { TheoryTopicId = TOPIC, UserId = TestUserId };
        TheoryValidationResult correct = new() { Outcome = AttemptOutcome.Correct, Score = 0.75 };
        for (int i = 0; i < 7; i++)
        {
            TheoryTrainerEngine engine = new();
            TheoryQuestion question = new() { TopicId = TOPIC, CoverageItemKey = i.ToString() };
            PracticeAttempt attempt = engine.RecordAttempt(TestUserId, live, question, correct);
            TheoryTrainerEngine.ApplyAttempt(replay, attempt);
            Assert.Equal(live.MasteryScore, replay.MasteryScore);
            Assert.Equal(live.NextReviewAtUtc, replay.NextReviewAtUtc);
        }

        Assert.Equal(180, replay.IntervalDays);
        Assert.Equal(TheoryTopicStatus.Completed, replay.Status);
        TheoryTrainerEngine restored = new();
        restored.RestoreCoverage(replay);
        Assert.Equal(7, restored.GetCoveredItemKeys(TestUserId, TOPIC).Count);
        TheoryTrainerEngine.ApplyAttempt(replay, new PracticeAttempt { TheoryTopicId = TOPIC, Outcome = AttemptOutcome.Incorrect });
        Assert.Equal(TheoryTopicStatus.Completed, replay.Status);
    }

    [Fact]
    public void Exercise1_FindNoteOnFretboard_ValidatesAnyOctaveOrRestrictedString()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 10);
        var q = engine.GenerateQuestion(TheoryExerciseType.FindNoteOnFretboard, maxFret: 12);

        // Find an actual valid position on string 1 for TargetPitchClass
        var validFret = Enumerable.Range(0, 12)
            .First(f => Tuning.Standard.GetPitchClass(1, f) == q.TargetPitchClass);

        var correct = engine.ValidateAnswer(q, TheoryAnswer.FretboardPosition(1, validFret));
        Assert.True(correct.IsCorrect);

        var wrongFret = (validFret + 1) % 12;
        var wrong = engine.ValidateAnswer(q, TheoryAnswer.FretboardPosition(1, wrongFret));
        Assert.False(wrong.IsCorrect);

        // Restricted string check (Stage 3: 6th or 5th string only)
        var restrictedQ = engine.GenerateQuestion(
            TheoryExerciseType.FindNoteOnFretboard,
            maxFret: 12,
            restrictedStringNumber: 6);
        var matchingFretOnString1 = Enumerable.Range(0, 12)
            .First(f => Tuning.Standard.GetPitchClass(1, f) == restrictedQ.TargetPitchClass);
        var wrongString = engine.ValidateAnswer(restrictedQ, TheoryAnswer.FretboardPosition(1, matchingFretOnString1));
        Assert.False(wrongString.IsCorrect);
    }

    [Fact]
    public void Exercise2_IdentifyFretboardPosition_ValidatesSymbolAndRussianName()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 12);
        var q = engine.GenerateQuestion(TheoryExerciseType.IdentifyFretboardPosition);

        var expectedSymbol = NoteNameHelper.ToSymbol(q.TargetPitchClass!.Value);
        var expectedRussian = NoteNameHelper.ToRussianName(q.TargetPitchClass!.Value);

        Assert.True(engine.ValidateAnswer(q, TheoryAnswer.NoteName(expectedSymbol)).IsCorrect);
        Assert.True(engine.ValidateAnswer(q, TheoryAnswer.NoteName(expectedRussian)).IsCorrect);

        var wrongPc = (PitchClass)(((int)q.TargetPitchClass.Value + 1) % 12);
        Assert.False(engine.ValidateAnswer(q, TheoryAnswer.NoteName(NoteNameHelper.ToSymbol(wrongPc))).IsCorrect);
    }

    [Fact]
    public void Exercise3_ReadNoteOnStaff_GeneratesTransposedGuitarNoteAndValidates()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 15);
        var q = engine.GenerateQuestion(TheoryExerciseType.ReadNoteOnStaff);

        Assert.NotNull(q.WrittenMidiNote);
        Assert.NotNull(q.TargetMidiNote);
        Assert.Equal(q.TargetMidiNote.Value + 12, q.WrittenMidiNote.Value);

        var expected = NoteNameHelper.ToSymbol(q.TargetPitchClass!.Value);
        Assert.True(engine.ValidateAnswer(q, TheoryAnswer.NoteName(expected)).IsCorrect);
        Assert.False(engine.ValidateAnswer(q, TheoryAnswer.NoteName("")).IsCorrect);
    }

    [Fact]
    public void Exercise4_TranslateRussianSymbol_EnforcesDirectionAndEnharmonics()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 21);

        // Generate until we see both directions covered deterministically
        var seenRussianTarget = false;
        var seenSymbolTarget = false;

        for (var i = 0; i < 30; i++)
        {
            var q = engine.GenerateQuestion(TheoryExerciseType.TranslateRussianSymbol);
            if (q.ExpectRussianAnswer)
            {
                seenRussianTarget = true;
                Assert.True(engine.ValidateAnswer(q, TheoryAnswer.NoteName(q.TargetRussianName!)).IsCorrect);
                // Answering with Latin symbol when Russian solfege was requested must fail
                Assert.False(engine.ValidateAnswer(q, TheoryAnswer.NoteName(q.TargetNoteSymbol!)).IsCorrect);
            }
            else
            {
                seenSymbolTarget = true;
                Assert.True(engine.ValidateAnswer(q, TheoryAnswer.NoteName(q.TargetNoteSymbol!)).IsCorrect);
                // Answering with Russian when Latin symbol was requested must fail
                Assert.False(engine.ValidateAnswer(q, TheoryAnswer.NoteName(q.TargetRussianName!)).IsCorrect);
            }
        }

        Assert.True(seenRussianTarget && seenSymbolTarget);
    }

    [Fact]
    public void Exercise5_IdentifyDuration_ValidatesSelectedDuration()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 33);
        var q = engine.GenerateQuestion(TheoryExerciseType.IdentifyDuration);

        Assert.NotNull(q.TargetDuration);
        Assert.Equal(4, q.Choices.Count);
        Assert.True(engine.ValidateAnswer(q, TheoryAnswer.Duration(q.TargetDuration.Value)).IsCorrect);

        var other = Enum.GetValues<RhythmDurationKind>().First(d => d != q.TargetDuration.Value);
        Assert.False(engine.ValidateAnswer(q, TheoryAnswer.Duration(other)).IsCorrect);
    }

    [Theory]
    [InlineData("2/4", 8)]
    [InlineData("3/4", 12)]
    [InlineData("4/4", 16)]
    [InlineData("6/8", 12)]
    public void Exercise6_BuildRhythmBar_Supports24_34_44_68(string timeSignature, int expectedSixteenths)
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 44);
        var q = engine.GenerateQuestion(TheoryExerciseType.BuildRhythmBar, timeSignature: timeSignature);

        Assert.Equal(expectedSixteenths, q.RequiredSixteenthUnits);

        // Build an exact valid bar sequence
        var validSequence = timeSignature switch
        {
            "2/4" => new[] { RhythmDurationKind.Quarter, RhythmDurationKind.Eighth, RhythmDurationKind.Eighth },
            "3/4" => new[] { RhythmDurationKind.Half, RhythmDurationKind.Quarter },
            "4/4" => new[] { RhythmDurationKind.Quarter, RhythmDurationKind.Quarter, RhythmDurationKind.Half },
            "6/8" => new[] { RhythmDurationKind.DottedQuarter, RhythmDurationKind.Eighth, RhythmDurationKind.Eighth, RhythmDurationKind.EighthRest },
            _ => throw new InvalidOperationException()
        };

        Assert.True(engine.ValidateAnswer(q, TheoryAnswer.RhythmSequence(validSequence)).IsCorrect);

        // Underfilled and overfilled bars must fail
        Assert.False(engine.ValidateAnswer(q, TheoryAnswer.RhythmSequence([RhythmDurationKind.Quarter])).IsCorrect);
        Assert.False(engine.ValidateAnswer(q, TheoryAnswer.RhythmSequence([RhythmDurationKind.Whole, RhythmDurationKind.Quarter])).IsCorrect);
    }

    [Fact]
    public void Exercise7_EvaluateRhythmTap_EvaluatesTimingAccuracyAndRejectsErrors()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 55);
        var q = engine.GenerateQuestion(TheoryExerciseType.EvaluateRhythmTap, timeSignature: "4/4", targetBpm: 120);

        // Exact taps shifted by +250 ms human start offset should pass
        var shiftedGoodTaps = q.ExpectedTapTimesMs.Select(t => t + 250.0 + 12.0).ToList();
        var goodResult = engine.ValidateAnswer(q, TheoryAnswer.RhythmTaps(shiftedGoodTaps));
        Assert.True(goodResult.IsCorrect);
        Assert.NotNull(goodResult.RhythmTapEvaluation);
        Assert.True(goodResult.RhythmTapEvaluation!.MeanAbsErrorMs <= 20.0);

        // Missing tap fails
        var missingTaps = shiftedGoodTaps.SkipLast(1).ToList();
        Assert.False(engine.ValidateAnswer(q, TheoryAnswer.RhythmTaps(missingTaps)).IsCorrect);

        // Badly mistimed tap (+220 ms error on 3rd tap) fails
        var offBeatTaps = shiftedGoodTaps.ToList();
        offBeatTaps[2] += 220.0;
        Assert.False(engine.ValidateAnswer(q, TheoryAnswer.RhythmTaps(offBeatTaps)).IsCorrect);
    }

    [Fact]
    public void Exercise8_ReadShortMelody_ValidatesSequenceNoteByNote()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 66);
        var q = engine.GenerateQuestion(TheoryExerciseType.ReadShortMelody);

        Assert.Equal(4, q.MelodyNotes.Count);
        var expectedAnswers = q.MelodyNotes.Select(n => NoteNameHelper.ToSymbol(n.PitchClass)).ToList();
        var pass = engine.ValidateAnswer(q, TheoryAnswer.MelodyNotes(expectedAnswers));
        Assert.True(pass.IsCorrect);
        Assert.Equal(1.0, pass.Score);

        var halfWrong = expectedAnswers.ToList();
        halfWrong[0] = NoteNameHelper.ToSymbol((PitchClass)(((int)q.MelodyNotes[0].PitchClass + 1) % 12));
        halfWrong[1] = NoteNameHelper.ToSymbol((PitchClass)(((int)q.MelodyNotes[1].PitchClass + 1) % 12));
        var partial = engine.ValidateAnswer(q, TheoryAnswer.MelodyNotes(halfWrong));
        Assert.False(partial.IsCorrect);
        Assert.Equal(0.5, partial.Score, precision: 2);
    }

    [Fact]
    public void Exercise9_PlaySingleNote_ValidatesAudioFrequencyConfidenceAndManualFallback()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 77);
        var q = engine.GenerateQuestion(TheoryExerciseType.PlaySingleNote);

        // Slightly detuned by +15 cents still passes within 35-cent tolerance
        var slightlySharpHz = q.TargetFrequencyHz!.Value * Math.Pow(2.0, 15.0 / 1200.0);
        Assert.True(engine.ValidateAnswer(q, TheoryAnswer.PlayedAudio(slightlySharpHz, confidence: 0.92)).IsCorrect);

        // Whole semitone off fails
        var semitoneOffHz = q.TargetFrequencyHz.Value * Math.Pow(2.0, 100.0 / 1200.0);
        var wrongRes = engine.ValidateAnswer(q, TheoryAnswer.PlayedAudio(semitoneOffHz, confidence: 0.90));
        Assert.Equal(AttemptOutcome.Incorrect, wrongRes.Outcome);

        // Low confidence yields LowConfidence (not Incorrect)
        var lowConfRes = engine.ValidateAnswer(q, TheoryAnswer.PlayedAudio(slightlySharpHz, confidence: 0.25));
        Assert.Equal(AttemptOutcome.LowConfidence, lowConfRes.Outcome);

        // Manual fallback works
        Assert.True(engine.ValidateAnswer(q, TheoryAnswer.ManualPlayConfirmation(true)).IsCorrect);
    }

    [Fact]
    public void TopicProgression_AllowsImmediateAccessToAnyStageSkippingAndSeparateTracking()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 88);
        var skillStage1 = new TheorySkill
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            TheoryTopicId = "theory-stage-1"
        };

        engine.MarkTopicSkipped(skillStage1);
        Assert.Equal(TheoryTopicStatus.Skipped, skillStage1.Status);

        // Learner jumps straight to Stage 7 (Rhythm) without completing Stages 1..6
        var stage7Question = engine.GenerateQuestionForTopic("theory-stage-7", TheoryExerciseType.BuildRhythmBar);
        var progression = engine.GetTopicProgression([skillStage1]);

        Assert.Equal(9, progression.Count);
        Assert.All(progression, p => Assert.True(p.IsAccessible));
        Assert.Equal(TheoryTopicStatus.Skipped, progression[0].Status);

        var stage7Skill = new TheorySkill
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            TheoryTopicId = "theory-stage-7"
        };
        var validation = new TheoryValidationResult { Outcome = AttemptOutcome.Correct, Score = 1.0 };
        var attempt = engine.RecordAttempt(TestUserId, stage7Skill, stage7Question, validation, responseTimeMs: 2100);

        Assert.Equal(PracticeModuleType.Theory, attempt.ModuleType);
        Assert.Null(attempt.TargetChordId);
        Assert.Equal("theory-stage-7", attempt.TheoryTopicId);
        Assert.Equal(TheoryTopicStatus.InProgress, stage7Skill.Status);
        Assert.True(stage7Skill.MasteryScore > 0);
    }

    [Fact]
    public void Exercise5_IdentifyDuration_DoesNotLeakCodeInPromptText()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 101);
        for (var i = 0; i < 20; i++)
        {
            var q = engine.GenerateQuestion(TheoryExerciseType.IdentifyDuration, "theory-stage-6", tier: TheoryDifficultyTier.Tier3_Full);
            var descriptor = TheoryTrainerEngine.GetDurationDescriptor(q.TargetDuration!.Value);

            Assert.DoesNotContain(descriptor.Code, q.PromptText, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrWhiteSpace(q.ExplanationText));
        }
    }

    [Fact]
    public void Stage1_Tier1_OnlyNaturalNotes_AndTier3IncludesAccidentals()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 102);
        PitchClass[] naturals = [PitchClass.C, PitchClass.D, PitchClass.E, PitchClass.F, PitchClass.G, PitchClass.A, PitchClass.B];

        for (var i = 0; i < 25; i++)
        {
            var q = engine.GenerateQuestionForTopic("theory-stage-1", TheoryExerciseType.TranslateRussianSymbol, TheoryDifficultyTier.Tier1_Basics);
            Assert.Contains(q.TargetPitchClass!.Value, naturals);
        }

        var seenAccidental = false;
        for (var i = 0; i < 40; i++)
        {
            var q = engine.GenerateQuestionForTopic("theory-stage-1", TheoryExerciseType.TranslateRussianSymbol, TheoryDifficultyTier.Tier3_Full);
            if (!naturals.Contains(q.TargetPitchClass!.Value))
            {
                seenAccidental = true;
                break;
            }
        }

        Assert.True(seenAccidental);
    }

    [Fact]
    public void Stage2_OnlyDrillsOpenStrings_AndRequiresAll6StringsBeforeCompletion()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 103);
        var skill = new TheorySkill
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            TheoryTopicId = "theory-stage-2"
        };

        // 4 lucky guesses on the same open string must NOT mark Stage 2 Completed
        for (var i = 0; i < 4; i++)
        {
            var sameStringQ = engine.GenerateQuestion(
                TheoryExerciseType.IdentifyFretboardPosition,
                topicId: "theory-stage-2",
                maxFret: 0,
                restrictedStringNumber: 6);
            Assert.Equal(0, sameStringQ.MaxFret);
            Assert.Equal(0, sameStringQ.HighlightedFret);
            Assert.All(sameStringQ.TargetFretboardPositions, p => Assert.Equal(0, p.Fret));

            var res = engine.ValidateAnswer(sameStringQ, TheoryAnswer.NoteName(sameStringQ.TargetNoteSymbol!));
            engine.RecordAttempt(TestUserId, skill, sameStringQ, res);
        }

        Assert.NotEqual(TheoryTopicStatus.Completed, skill.Status);

        // Now cover all 6 open strings
        for (var s = 1; s <= 6; s++)
        {
            var q = engine.GenerateQuestion(
                TheoryExerciseType.IdentifyFretboardPosition,
                topicId: "theory-stage-2",
                maxFret: 0,
                restrictedStringNumber: s);
            var res = engine.ValidateAnswer(q, TheoryAnswer.NoteName(q.TargetNoteSymbol!));
            engine.RecordAttempt(TestUserId, skill, q, res);
        }

        Assert.Equal(TheoryTopicStatus.Completed, skill.Status);
        Assert.Equal(6, engine.GetCoveredItemKeys(TestUserId, "theory-stage-2").Count);
    }

    [Fact]
    public void Stage3_Tier1_OnlyNaturalNotesOnFrets0To5()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 104);
        PitchClass[] naturals = [PitchClass.C, PitchClass.D, PitchClass.E, PitchClass.F, PitchClass.G, PitchClass.A, PitchClass.B];

        for (var i = 0; i < 30; i++)
        {
            var q = engine.GenerateQuestionForTopic(
                "theory-stage-3",
                TheoryExerciseType.IdentifyFretboardPosition,
                TheoryDifficultyTier.Tier1_Basics);

            Assert.InRange(q.HighlightedStringNumber!.Value, 5, 6);
            Assert.InRange(q.HighlightedFret!.Value, 0, 5);
            Assert.Contains(q.TargetPitchClass!.Value, naturals);
        }

        var fullQ = engine.GenerateQuestionForTopic(
            "theory-stage-3",
            TheoryExerciseType.FindNoteOnFretboard,
            TheoryDifficultyTier.Tier3_Full);
        Assert.Equal(12, fullQ.MaxFret);
    }

    [Fact]
    public void MicroLessons_ExistForAll9Stages_WithRulesStepsAndInteractiveExamples()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 105);
        var lessons = engine.GetAllMicroLessons();

        Assert.Equal(9, lessons.Count);
        foreach (var lesson in lessons)
        {
            Assert.False(string.IsNullOrWhiteSpace(lesson.KeyTakeaway));
            Assert.Equal(3, lesson.Rules.Count);
            Assert.Equal(3, lesson.Steps.Count);
            Assert.Equal(TheoryLessonStepKind.Understand, lesson.Steps[0].Kind);
            Assert.Equal(TheoryLessonStepKind.Try, lesson.Steps[1].Kind);
            Assert.Equal(TheoryLessonStepKind.Master, lesson.Steps[2].Kind);
            Assert.NotEmpty(lesson.Examples);
        }

        var stage2 = engine.GetMicroLesson("theory-stage-2");
        Assert.Equal(6, stage2.Examples.Count);
        Assert.All(stage2.Examples, ex => Assert.Equal(0, ex.Fret));

        var stage9 = engine.GetMicroLesson("theory-stage-9");
        Assert.Contains(stage9.Examples, ex => ex.MidiNotes is { Count: >= 3 });
    }

    [Fact]
    public void MistakeFeedback_IncludesExplanationFrequenciesAndFretboardPositions()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 106);
        var q = engine.GenerateQuestionForTopic("theory-stage-3", TheoryExerciseType.IdentifyFretboardPosition);

        var wrongPc = (PitchClass)(((int)q.TargetPitchClass!.Value + 1) % 12);
        var result = engine.ValidateAnswer(q, TheoryAnswer.NoteName(NoteNameHelper.ToSymbol(wrongPc)));

        Assert.False(result.IsCorrect);
        Assert.False(string.IsNullOrWhiteSpace(result.ExplanationText));
        Assert.NotEmpty(result.CorrectionFrequenciesHz);
        Assert.NotEmpty(result.CorrectionFretboardPositions);
    }

    [Fact]
    public void Exercise10_IdentifyIntervalOrChordFormula_GeneratesAndValidates()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 107);
        var q = engine.GenerateQuestionForTopic(
            "theory-stage-9",
            TheoryExerciseType.IdentifyIntervalOrChordFormula,
            TheoryDifficultyTier.Tier2_Practice);

        Assert.False(string.IsNullOrWhiteSpace(q.FormulaText));
        Assert.False(string.IsNullOrWhiteSpace(q.TargetChordOrIntervalName));
        Assert.Equal(4, q.Choices.Count);
        Assert.NotEmpty(q.TargetMidiNotes);
        Assert.Equal(q.TargetMidiNotes.Count, q.TargetFrequenciesHz.Count);
        Assert.NotEmpty(q.TargetFretboardPositions);

        var pass = engine.ValidateAnswer(q, TheoryAnswer.NoteName(q.TargetChordOrIntervalName!));
        Assert.True(pass.IsCorrect);

        var wrongChoice = q.Choices.First(c => !string.Equals(c, q.TargetChordOrIntervalName, StringComparison.OrdinalIgnoreCase));
        var fail = engine.ValidateAnswer(q, TheoryAnswer.NoteName(wrongChoice));
        Assert.False(fail.IsCorrect);
        Assert.NotEmpty(fail.CorrectionFrequenciesHz);
    }

    [Fact]
    public void Exercise11_BuildChordFormula_ValidatesExactNoteSetAndPartialScore()
    {
        var engine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 108);
        var q = engine.GenerateQuestionForTopic(
            "theory-stage-9",
            TheoryExerciseType.BuildChordFormula,
            TheoryDifficultyTier.Tier2_Practice);

        Assert.NotEmpty(q.ExpectedNoteTokens);
        Assert.True(q.AvailableNoteTokens.Count >= q.ExpectedNoteTokens.Count);
        Assert.NotEmpty(q.TargetMidiNotes);
        Assert.NotEmpty(q.TargetFrequenciesHz);
        Assert.NotEmpty(q.TargetFretboardPositions);

        var pass = engine.ValidateAnswer(q, TheoryAnswer.NoteTokens(q.ExpectedNoteTokens));
        Assert.True(pass.IsCorrect);
        Assert.Equal(1.0, pass.Score);

        var partial = engine.ValidateAnswer(q, TheoryAnswer.NoteTokens(q.ExpectedNoteTokens.Take(1).ToList()));
        Assert.False(partial.IsCorrect);
        Assert.InRange(partial.Score, 0.1, 0.9);
    }
}
