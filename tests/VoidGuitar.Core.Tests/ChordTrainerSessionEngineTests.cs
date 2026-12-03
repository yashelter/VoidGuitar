using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Tests;

public class ChordTrainerSessionEngineTests
{
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public void ModesAtoD_GenerateExpectedPromptsAndHidingFlags()
    {
        var chord = DefaultChordCatalog.FindBySymbol("Dm")!;

        var engineA = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.NameToChord,
            ChordPool = [chord]
        });
        var qA = engineA.NextQuestion();
        Assert.False(qA.ShouldHideChordName);
        Assert.True(qA.ShouldHideChordShape);

        var engineB = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.ShapeToName,
            ChordPool = DefaultChordCatalog.All,
            RandomSeed = 42
        });
        var qB = engineB.PresentChord(chord);
        Assert.True(qB.ShouldHideChordName);
        Assert.False(qB.ShouldHideChordShape);
        Assert.Equal(4, qB.Choices.Count);
        Assert.Contains(qB.Choices, c => c.ChordId == "Dm");

        var engineC = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.RussianToSymbol,
            ChordPool = DefaultChordCatalog.All,
            RandomSeed = 42
        });
        var qC = engineC.PresentChord(chord);
        Assert.Contains("Ре минор", qC.PromptText);
        Assert.Contains(qC.Choices, c => c.DisplayLabel == "Dm");

        var engineD = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.SymbolToRussian,
            ChordPool = DefaultChordCatalog.All,
            RandomSeed = 42
        });
        var qD = engineD.PresentChord(chord);
        Assert.Contains("Dm", qD.PromptText);
        Assert.Contains(qD.Choices, c => c.DisplayLabel == "Ре минор");
    }

    [Fact]
    public void HintSystem_RevealsAll5GradualLevelsAndTracksDepth()
    {
        var am = DefaultChordCatalog.FindBySymbol("Am")!;
        var engine = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.NameToChord,
            ChordPool = [am]
        });

        engine.NextQuestion();
        Assert.Equal(ChordHintLevel.None, engine.CurrentHintLevel);

        var h1 = engine.RevealNextHint();
        Assert.Equal(ChordHintLevel.NameTypeAndNotes, h1.Level);
        Assert.Contains("A", h1.SummaryText);
        Assert.Null(h1.FullShape);

        var h2 = engine.RevealNextHint();
        Assert.Equal(ChordHintLevel.SoundingMutedAndBass, h2.Level);
        Assert.Equal([6], h2.MutedStrings);
        Assert.Equal(5, h2.BassString);

        var h3 = engine.RevealNextHint();
        Assert.Equal(ChordHintLevel.PartialShape, h3.Level);
        Assert.NotEmpty(h3.PartialPositions);
        Assert.Null(h3.FullShape);

        var h4 = engine.RevealNextHint();
        Assert.Equal(ChordHintLevel.FullShape, h4.Level);
        Assert.NotNull(h4.FullShape);
        Assert.Empty(h4.AudioPreviewFrequenciesHz);

        var h5 = engine.RevealNextHint();
        Assert.Equal(ChordHintLevel.AudioPreview, h5.Level);
        Assert.Equal(5, h5.AudioPreviewFrequenciesHz.Count); // Am has 5 sounding strings (5..1)

        // Repeated calls clamp at level 5
        var h5Again = engine.RevealNextHint();
        Assert.Equal(ChordHintLevel.AudioPreview, h5Again.Level);
        Assert.Equal(5, engine.HintsUsedForCurrent);
    }

    [Fact]
    public void SkillUpdates_ModeC_UpdatesSymbolKnowledgeWithoutInflatingAudioOrShape()
    {
        var dm = DefaultChordCatalog.FindBySymbol("Dm")!;
        var engine = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.RussianToSymbol,
            ChordPool = [dm]
        });

        engine.NextQuestion();
        var result = engine.SubmitAnswer("Dm", VerificationMethod.InteractiveUi, responseTimeMs: 1200);

        Assert.True(result.IsCorrect);
        Assert.True(result.UpdatedSkill.SymbolKnowledge > 0);
        Assert.Equal(0.0, result.UpdatedSkill.RussianNameKnowledge);
        Assert.Equal(0.0, result.UpdatedSkill.ShapeRecognition);
        Assert.Equal(0.0, result.UpdatedSkill.ShapeRecall);
        Assert.Equal(0.0, result.UpdatedSkill.AudioExecution);
        Assert.Equal(1200.0, result.UpdatedSkill.AverageResponseTimeMs);
    }

    [Fact]
    public void SkillUpdates_ModeDAndModeB_UpdateOnlyTheirOwnDimensions()
    {
        var g = DefaultChordCatalog.FindBySymbol("G")!;

        // Mode D: Symbol -> Russian
        var engineD = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.SymbolToRussian,
            ChordPool = [g]
        });
        engineD.NextQuestion();
        var resD = engineD.SubmitAnswer("Соль мажор", responseTimeMs: 900);
        Assert.True(resD.IsCorrect);
        Assert.True(resD.UpdatedSkill.RussianNameKnowledge > 0);
        Assert.Equal(0.0, resD.UpdatedSkill.AudioExecution);
        Assert.Equal(0.0, resD.UpdatedSkill.ShapeRecall);

        // Mode B: Shape -> Name
        var engineB = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.ShapeToName,
            ChordPool = [g]
        });
        engineB.NextQuestion();
        var resB = engineB.SubmitAnswer("G", responseTimeMs: 1100);
        Assert.True(resB.IsCorrect);
        Assert.True(resB.UpdatedSkill.ShapeRecognition > 0);
        Assert.Equal(0.0, resB.UpdatedSkill.AudioExecution);
        Assert.Equal(0.0, resB.UpdatedSkill.ShapeRecall);
    }

    [Fact]
    public void SkillUpdates_ModeA_SeparatesManualFromAudioAndPenalizesHints()
    {
        var c = DefaultChordCatalog.FindBySymbol("C")!;

        // 1. Manual confirmation with 0 hints updates ShapeRecall, not AudioExecution
        var manualEngine = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.NameToChord,
            ChordPool = [c]
        });
        manualEngine.NextQuestion();
        var manualRes = manualEngine.SubmitAnswer(
            "C",
            VerificationMethod.ManualConfirmation,
            responseTimeMs: 1400,
            forcedOutcome: AttemptOutcome.Correct);

        Assert.True(manualRes.UpdatedSkill.ShapeRecall > 0.2);
        Assert.Equal(0.0, manualRes.UpdatedSkill.AudioExecution);

        // 2. Using 4 hints penalizes existing ShapeRecall compared to 0 hints
        var preSeededSkill = new ChordSkill
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            ChordId = "C",
            ShapeRecall = 0.70,
            AudioExecution = 0.50,
            TotalAttempts = 4,
            CorrectAttempts = 4
        };
        var hintedEngine = new ChordTrainerSessionEngine(
            new ChordTrainerSessionOptions
            {
                UserId = TestUserId,
                Mode = ChordTrainerMode.NameToChord,
                ChordPool = [c]
            },
            existingSkills: [preSeededSkill]);

        hintedEngine.NextQuestion();
        hintedEngine.RevealNextHint(); // 1
        hintedEngine.RevealNextHint(); // 2
        hintedEngine.RevealNextHint(); // 3
        hintedEngine.RevealNextHint(); // 4 (full shape shown!)

        var hintedRes = hintedEngine.SubmitAnswer(
            "C",
            VerificationMethod.AudioVerified,
            responseTimeMs: 3200,
            audioConfidence: 0.91,
            forcedOutcome: AttemptOutcome.Correct);

        Assert.Equal(4, hintedRes.Attempt.HintsUsed);
        Assert.True(hintedRes.UpdatedSkill.ShapeRecall < 0.70);
        Assert.True(hintedRes.UpdatedSkill.AudioExecution > 0.50);

        // 3. LowConfidence audio result does NOT penalize ShapeRecall or AudioExecution
        var recallBefore = hintedRes.UpdatedSkill.ShapeRecall;
        var audioBefore = hintedRes.UpdatedSkill.AudioExecution;
        hintedEngine.NextQuestion();
        var lowConfRes = hintedEngine.SubmitAnswer(
            null,
            VerificationMethod.AudioVerified,
            responseTimeMs: 1800,
            audioConfidence: 0.31,
            forcedOutcome: AttemptOutcome.LowConfidence);

        Assert.False(lowConfRes.IsCorrect);
        Assert.Equal(recallBefore, lowConfRes.UpdatedSkill.ShapeRecall);
        Assert.Equal(audioBefore, lowConfRes.UpdatedSkill.AudioExecution);
    }

    [Fact]
    public void AdaptiveModeE_PrioritizesWeakDueAndSongChordsAndRespectsExclusions()
    {
        var now = new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);
        var c = DefaultChordCatalog.FindBySymbol("C")!;
        var am = DefaultChordCatalog.FindBySymbol("Am")!;
        var f = DefaultChordCatalog.FindBySymbol("F")!;
        var g = DefaultChordCatalog.FindBySymbol("G")!;

        var existingSkills = new List<ChordSkill>
        {
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                ChordId = "C",
                SymbolKnowledge = 0.95,
                RussianNameKnowledge = 0.95,
                ShapeRecognition = 0.95,
                ShapeRecall = 0.95,
                AudioExecution = 0.95,
                TotalAttempts = 10,
                CorrectAttempts = 10,
                NextReviewAtUtc = now.AddDays(14)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                ChordId = "F",
                SymbolKnowledge = 0.8,
                RussianNameKnowledge = 0.8,
                ShapeRecognition = 0.7,
                ShapeRecall = 0.1,
                AudioExecution = 0.1,
                TotalAttempts = 5,
                CorrectAttempts = 1,
                NextReviewAtUtc = now.AddHours(-2) // Due and weak!
            }
        };

        var engine = new ChordTrainerSessionEngine(
            new ChordTrainerSessionOptions
            {
                UserId = TestUserId,
                Mode = ChordTrainerMode.AdaptiveRandom,
                ChordPool = [c, am, f, g],
                ExcludedChordIds = ["Am"],
                ActiveSongChordIds = ["F"],
                RandomSeed = 7
            },
            existingSkills);

        var first = engine.NextQuestion(now);
        Assert.Equal("F", first.Chord.Id);
        Assert.Equal(ChordTrainerMode.NameToChord, first.EffectiveSubMode); // Weakest skill is ShapeRecall (0.1)

        // Excluded chord Am must never appear
        for (var i = 0; i < 6; i++)
        {
            var q = engine.NextQuestion(now);
            Assert.NotEqual("Am", q.Chord.Id);
        }
    }

    [Fact]
    public void SessionLifecycle_SupportsPauseResumeRepeatSkipAndFinish()
    {
        var e = DefaultChordCatalog.FindBySymbol("E")!;
        var engine = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = TestUserId,
            Mode = ChordTrainerMode.NameToChord,
            ChordPool = [e]
        });

        engine.NextQuestion();
        engine.RevealNextHint();
        engine.Pause();
        Assert.True(engine.IsPaused);
        engine.Resume();
        Assert.False(engine.IsPaused);

        var repeated = engine.RepeatCurrent();
        Assert.Equal("E", repeated.Chord.Id);
        Assert.Equal(0, engine.HintsUsedForCurrent);

        var skipped = engine.SkipCurrent(500);
        Assert.Equal(AttemptOutcome.Skipped, skipped.Attempt.Outcome);
        Assert.Equal(0, engine.Session.TotalAttempts);

        var finished = engine.FinishSession();
        Assert.True(engine.IsCompleted);
        Assert.NotNull(finished.EndedAtUtc);
    }
}
