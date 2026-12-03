using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Tests;

public class SpacedRepetitionAndAdaptiveTests
{
    private static readonly Guid TestUserId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly DateTimeOffset BaseNow = new(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SpacedRepetitionScheduler_Follows1_3_7_14_30LadderAndResetsOnMistake()
    {
        var scheduler = new SpacedRepetitionScheduler();
        var skill = new ChordSkill
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            ChordId = "C"
        };

        int[] expectedIntervals = [1, 3, 7, 14, 30];
        var currentNow = BaseNow;

        for (var stage = 0; stage < expectedIntervals.Length; stage++)
        {
            var result = scheduler.UpdateChordSkill(
                skill,
                AttemptOutcome.Correct,
                responseTimeMs: 1400,
                hintsUsed: 0,
                nowUtc: currentNow);

            Assert.Equal(stage + 1, skill.RepetitionStage);
            Assert.Equal(expectedIntervals[stage], result.IntervalDays);
            Assert.Equal(currentNow.AddDays(expectedIntervals[stage]), skill.NextReviewAtUtc);
            currentNow = currentNow.AddDays(expectedIntervals[stage]);
        }

        // Mistake resets back to stage 0 (immediate review) and lowers ease factor
        var easeBeforeMistake = skill.EaseFactor;
        var failResult = scheduler.UpdateChordSkill(
            skill,
            AttemptOutcome.Incorrect,
            responseTimeMs: 2500,
            hintsUsed: 0,
            nowUtc: currentNow);

        Assert.True(failResult.WasResetForImmediateReview);
        Assert.Equal(0, skill.RepetitionStage);
        Assert.Equal(0, skill.IntervalDays);
        Assert.Equal(currentNow, skill.NextReviewAtUtc);
        Assert.True(skill.EaseFactor < easeBeforeMistake);
    }

    [Fact]
    public void SpacedRepetitionScheduler_LowConfidenceAndHintsRespectIsolation()
    {
        var scheduler = new SpacedRepetitionScheduler();
        var skill = new ChordSkill
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            ChordId = "F",
            RepetitionStage = 3,
            IntervalDays = 7,
            EaseFactor = 2.5,
            NextReviewAtUtc = BaseNow.AddDays(7)
        };

        // LowConfidence must NOT alter RepetitionStage, EaseFactor, IntervalDays, or NextReviewAtUtc
        scheduler.UpdateChordSkill(skill, AttemptOutcome.LowConfidence, responseTimeMs: 3000, nowUtc: BaseNow);
        Assert.Equal(3, skill.RepetitionStage);
        Assert.Equal(7, skill.IntervalDays);
        Assert.Equal(2.5, skill.EaseFactor);
        Assert.Equal(BaseNow.AddDays(7), skill.NextReviewAtUtc);

        // Full hint (4 hints) prevents advancing beyond stage 1 / 1 day
        var hintedSchedule = scheduler.UpdateChordSkill(skill, AttemptOutcome.Correct, responseTimeMs: 3000, hintsUsed: 4, nowUtc: BaseNow);
        Assert.Equal(1, hintedSchedule.NewRepetitionStage);
        Assert.Equal(1, hintedSchedule.IntervalDays);

        // Transition & Theory skills track separately
        var transition = new ChordTransitionSkill { Id = Guid.NewGuid(), UserId = TestUserId, FromChordId = "C", ToChordId = "G" };
        var trRes = scheduler.UpdateTransitionSkill(transition, AttemptOutcome.Correct, transitionTimeMs: 650, rhythmOffsetMs: 20, nowUtc: BaseNow);
        Assert.Equal(1, trRes.IntervalDays);
        Assert.Equal(1, transition.RepetitionStage);

        var theory = new TheorySkill { Id = Guid.NewGuid(), UserId = TestUserId, TheoryTopicId = "theory-stage-1" };
        var thRes = scheduler.UpdateTheorySkill(theory, AttemptOutcome.Correct, responseTimeMs: 1200, nowUtc: BaseNow);
        Assert.Equal(1, thRes.IntervalDays);
        Assert.Equal(1, theory.RepetitionStage);
    }

    [Fact]
    public void AdaptiveMaterialSelector_Applies60_25_15SplitAndPrioritizesActiveSongs()
    {
        var selector = new AdaptiveMaterialSelector();
        var catalog = DefaultChordCatalog.All; // 25 chords

        // Create 12 struggling/due chords, 7 well-learned consolidation chords, leaving 6 new chords
        var skills = new List<ChordSkill>();
        for (var i = 0; i < 12; i++)
        {
            skills.Add(new ChordSkill
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                ChordId = catalog[i].Id,
                SymbolKnowledge = 0.4,
                ShapeRecall = 0.3,
                TotalAttempts = 4,
                CorrectAttempts = 2,
                NextReviewAtUtc = BaseNow.AddHours(-1)
            });
        }

        for (var i = 12; i < 19; i++)
        {
            skills.Add(new ChordSkill
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                ChordId = catalog[i].Id,
                SymbolKnowledge = 0.95,
                RussianNameKnowledge = 0.95,
                ShapeRecognition = 0.90,
                ShapeRecall = 0.90,
                AudioExecution = 0.90,
                TotalAttempts = 10,
                CorrectAttempts = 10,
                RepetitionStage = 4,
                LastPracticedAtUtc = BaseNow.AddDays(-2),
                NextReviewAtUtc = BaseNow.AddDays(12)
            });
        }

        // Remaining catalog[19..24] are brand new; mark catalog[24] (E5) as needed by an active song!
        var songChordId = catalog[24].Id;
        var result = selector.SelectChords(new AdaptiveSelectionRequest
        {
            TotalItems = 20,
            CatalogChords = catalog,
            ChordSkills = skills,
            ActiveSongChordIds = [songChordId],
            NowUtc = BaseNow
        });

        Assert.True(result.AdaptiveModeUsed);
        Assert.Equal(20, result.Items.Count);
        Assert.Equal(12, result.StrugglingOrDueCount); // 60% of 20 = 12
        Assert.Equal(5, result.NewMaterialCount);      // 25% of 20 = 5
        Assert.Equal(3, result.ConsolidationCount);    // 15% of 20 = 3

        var firstNew = result.Items.First(i => i.Bucket == AdaptiveBucket.NewMaterial);
        Assert.Equal(songChordId, firstNew.Chord.Id);
        Assert.True(firstNew.IsFromActiveSong);
    }

    [Fact]
    public void AdaptiveMaterialSelector_RedistributesUnusedQuotasAndHonorsUserOverrides()
    {
        var selector = new AdaptiveMaterialSelector();
        var catalog = DefaultChordCatalog.All.Take(10).ToList();

        // Only 2 struggling chords, 0 consolidation chords, 8 new chords -> 60/25/15 for 8 items (5, 2, 1)
        // Struggling only has 2 (short by 3), Consolidation has 0 (short by 1) -> redistributed to New!
        var skills = new List<ChordSkill>
        {
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                ChordId = catalog[0].Id,
                ShapeRecall = 0.2,
                TotalAttempts = 3,
                CorrectAttempts = 1,
                NextReviewAtUtc = BaseNow.AddMinutes(-10)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                ChordId = catalog[1].Id,
                ShapeRecall = 0.3,
                TotalAttempts = 3,
                CorrectAttempts = 1,
                NextReviewAtUtc = BaseNow.AddMinutes(-5)
            }
        };

        var settings = new UserSettings
        {
            UserId = TestUserId,
            AdaptiveModeEnabled = true,
            ExcludedChordIds = [catalog[2].Id],
            PrioritizedChordIds = [catalog[9].Id]
        };

        var result = selector.SelectChords(new AdaptiveSelectionRequest
        {
            TotalItems = 8,
            CatalogChords = catalog,
            ChordSkills = skills,
            UserSettings = settings,
            NowUtc = BaseNow
        });

        Assert.Equal(8, result.Items.Count);
        Assert.Equal(2, result.StrugglingOrDueCount);
        Assert.Equal(6, result.NewMaterialCount);
        Assert.Equal(0, result.ConsolidationCount);
        Assert.DoesNotContain(result.Items, i => i.Chord.Id == catalog[2].Id);
        Assert.Contains(result.Items, i => i.Chord.Id == catalog[9].Id);

        // Adaptive disabled override falls back to manual/catalog order while keeping exclusions
        settings.AdaptiveModeEnabled = false;
        var manualResult = selector.SelectChords(new AdaptiveSelectionRequest
        {
            TotalItems = 5,
            CatalogChords = catalog,
            ChordSkills = skills,
            UserSettings = settings,
            NowUtc = BaseNow
        });

        Assert.False(manualResult.AdaptiveModeUsed);
        Assert.Equal(5, manualResult.Items.Count);
        Assert.Equal(catalog[9].Id, manualResult.Items[0].Chord.Id); // Prioritized first
        Assert.DoesNotContain(manualResult.Items, i => i.Chord.Id == catalog[2].Id);
    }

    [Fact]
    public void AdaptiveMaterialSelector_SelectTransitions_KeepsDirectedPairsDistinctAndAppliesOverrides()
    {
        var selector = new AdaptiveMaterialSelector();
        var skills = new List<ChordTransitionSkill>
        {
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                FromChordId = "G",
                ToChordId = "D",
                TotalAttempts = 10,
                SuccessfulAttempts = 10,
                MedianTransitionTimeMs = 500,
                NextReviewAtUtc = BaseNow.AddDays(5)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                FromChordId = "D",
                ToChordId = "G",
                TotalAttempts = 10,
                SuccessfulAttempts = 5,
                MedianTransitionTimeMs = 1750,
                NextReviewAtUtc = BaseNow.AddHours(-1)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                FromChordId = "Am",
                ToChordId = "F",
                TotalAttempts = 4,
                SuccessfulAttempts = 2,
                MedianTransitionTimeMs = 1500
            }
        };

        var settings = new UserSettings
        {
            UserId = TestUserId,
            ExcludedChordIds = ["F"]
        };

        var selected = selector.SelectTransitions(
            totalPairs: 5,
            transitionSkills: skills,
            activeSongChordIds: ["D"],
            userSettings: settings,
            nowUtc: BaseNow);

        // Am -> F excluded because F is excluded; D -> G ranked before fast G -> D
        Assert.Equal(2, selected.Count);
        Assert.Equal("D", selected[0].FromChordId);
        Assert.Equal("G", selected[0].ToChordId);
        Assert.Equal(AdaptiveBucket.StrugglingOrDue, selected[0].Bucket);
        Assert.Equal("G", selected[1].FromChordId);
        Assert.Equal("D", selected[1].ToChordId);
        Assert.Equal(AdaptiveBucket.Consolidation, selected[1].Bucket);
    }
}
