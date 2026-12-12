using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Tests;

public class DailyWorkoutGeneratorTests
{
    private static readonly Guid TestUserId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly DateTimeOffset BaseNow = new(2026, 11, 17, 14, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(17)]
    public void GeneratePlan_AlwaysMatchesRequestedMinutesAcrossFull5BlockWorkout(int totalMinutes)
    {
        var generator = new DailyWorkoutGenerator();
        var sectionId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            Title = "Active Study Song",
            Artist = "Artist",
            Status = SongLearningStatus.Learning,
            ChordSymbols = ["Am", "F", "C", "G"],
            Sections =
            [
                new SongSection
                {
                    Id = sectionId,
                    Name = "Bridge",
                    StartBar = 17,
                    EndBar = 24,
                    MasteryScore = 0.35
                }
            ]
        };

        var transitions = new List<ChordTransitionSkill>
        {
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                FromChordId = "Am",
                ToChordId = "F",
                TotalAttempts = 6,
                SuccessfulAttempts = 3,
                MedianTransitionTimeMs = 1700
            }
        };

        var plan = generator.GeneratePlan(new DailyWorkoutRequest
        {
            UserId = TestUserId,
            TotalMinutes = totalMinutes,
            Songs = [song],
            TransitionSkills = transitions,
            NowUtc = BaseNow
        });

        Assert.Equal(totalMinutes, plan.PlannedDurationMinutes);
        Assert.Equal(5, plan.Blocks.Count);
        Assert.Equal(totalMinutes, plan.Blocks.Sum(b => b.DurationMinutes));
        Assert.All(plan.Blocks, b => Assert.True(b.DurationMinutes >= 1));

        var songBlock = plan.Blocks.Single(b => b.ModuleType == PracticeModuleType.Songs);
        Assert.Equal(song.Id, songBlock.TargetSongId);
        Assert.Equal(sectionId, songBlock.TargetSongSectionId);

        var transitionBlock = plan.Blocks.Single(b => b.ModuleType == PracticeModuleType.Transitions);
        Assert.Contains("Am->F", transitionBlock.TargetItemIds);
    }

    [Fact]
    public void GeneratePlan_RedistributesTimeWhenNoActiveSongsAndNoWeakTransitionsExist()
    {
        var generator = new DailyWorkoutGenerator();

        var plan = generator.GeneratePlan(new DailyWorkoutRequest
        {
            UserId = TestUserId,
            TotalMinutes = 20,
            Songs = [],
            TransitionSkills = [],
            NowUtc = BaseNow
        });

        Assert.Equal(20, plan.Blocks.Sum(b => b.DurationMinutes));
        Assert.DoesNotContain(plan.Blocks, b => b.ModuleType == PracticeModuleType.Songs);
        Assert.DoesNotContain(plan.Blocks, b => b.ModuleType == PracticeModuleType.Transitions);
        Assert.Equal(3, plan.Blocks.Count); // Exercises + Chords + Theory
    }

    [Fact]
    public void DailyWorkoutSummaryBuilder_ComputesTransitionSpeedAndBpmImprovements()
    {
        var plan = new PracticePlan
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            PlannedDurationMinutes = 20,
            Blocks =
            [
                new PracticePlanBlock { DurationMinutes = 5, IsCompleted = true, ModuleType = PracticeModuleType.Exercises },
                new PracticePlanBlock { DurationMinutes = 10, IsCompleted = true, ModuleType = PracticeModuleType.Transitions },
                new PracticePlanBlock { DurationMinutes = 5, IsSkipped = true, ModuleType = PracticeModuleType.Theory }
            ]
        };

        var historical = new List<PracticeAttempt>
        {
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "Am", ToChordId = "F", Outcome = AttemptOutcome.Correct, TransitionTimeMs = 1200, Bpm = 65 },
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "Am", ToChordId = "F", Outcome = AttemptOutcome.Correct, TransitionTimeMs = 1160, Bpm = 65 },
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Exercises, ExerciseId = "ex-finger-chromatic-1234", Outcome = AttemptOutcome.Correct, Bpm = 70 }
        };

        var session = new List<PracticeAttempt>
        {
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "Am", ToChordId = "F", Outcome = AttemptOutcome.Correct, TransitionTimeMs = 1000, Bpm = 72 },
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "Am", ToChordId = "F", Outcome = AttemptOutcome.Correct, TransitionTimeMs = 1000, Bpm = 72 },
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Exercises, ExerciseId = "ex-finger-chromatic-1234", Outcome = AttemptOutcome.Correct, Bpm = 75 }
        };

        var builder = new DailyWorkoutSummaryBuilder();
        var summary = builder.Build(plan, session, historical, activeDurationSeconds: 420);

        Assert.Equal(7, summary.ActualDurationMinutes);
        Assert.Equal(2, summary.CompletedBlocksCount);
        Assert.Equal(1, summary.SkippedBlocksCount);
        Assert.Equal(100.0, summary.OverallAccuracyPercent);

        var trDelta = Assert.Single(summary.TransitionImprovements);
        Assert.Equal(1180.0, trDelta.PreviousMedianMs);
        Assert.Equal(1000.0, trDelta.SessionMedianMs);
        Assert.Equal(-180.0, trDelta.DeltaMs);
        Assert.Equal(65, trDelta.PreviousBpm);
        Assert.Equal(72, trDelta.NewBpm);

        var exDelta = Assert.Single(summary.ExerciseTempoChanges);
        Assert.Equal(5, exDelta.DeltaBpm);
        Assert.Equal(2, summary.Highlights.Count);
    }
}
