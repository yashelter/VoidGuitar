using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Tests;

public class ExerciseProgressionServiceTests
{
    private static readonly Guid TestUserId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void SafeBpmProgression_RequiresAtLeastThreeConsecutiveCleanRunsBeforeSuggestingIncrease()
    {
        var service = new ExerciseProgressionService();
        var exercise = DefaultExerciseCatalog.FindById("ex-finger-chromatic-1234")!;
        var progress = new ExerciseProgress
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            ExerciseId = exercise.Id,
            CurrentWorkingBpm = 60
        };

        // Run 1: Clean -> no BPM bump yet
        var run1 = service.EvaluateRun(TestUserId, exercise, progress, ExerciseSelfAssessment.CleanAndEasy, 60, 120);
        Assert.Equal(1, run1.ConsecutiveCleanRuns);
        Assert.False(run1.ShouldSuggestBpmIncrease);
        Assert.Equal(60, run1.SuggestedBpm);
        Assert.Equal(AttemptOutcome.Correct, run1.Attempt.Outcome);

        // Run 2: Clean -> still < 3, no BPM bump yet
        var run2 = service.EvaluateRun(TestUserId, exercise, progress, ExerciseSelfAssessment.CleanAndEasy, 60, 120);
        Assert.Equal(2, run2.ConsecutiveCleanRuns);
        Assert.False(run2.ShouldSuggestBpmIncrease);
        Assert.Equal(60, run2.SuggestedBpm);

        // Run 3: Clean -> streak == 3 -> suggest +5 BPM!
        var run3 = service.EvaluateRun(TestUserId, exercise, progress, ExerciseSelfAssessment.CleanAndEasy, 60, 120);
        Assert.Equal(3, run3.ConsecutiveCleanRuns);
        Assert.True(run3.ShouldSuggestBpmIncrease);
        Assert.Equal(65, run3.SuggestedBpm);
        Assert.Equal(60, progress.BestCleanBpm);

        // Accepting the suggestion updates working BPM and resets streak for the new tempo
        service.ApplySuggestedBpm(progress, run3.SuggestedBpm);
        Assert.Equal(65, progress.CurrentWorkingBpm);
        Assert.Equal(0, progress.ConsecutiveCleanRuns);
    }

    [Fact]
    public void MistakesAndTooFast_ResetStreakAndHandleTempoRecommendation()
    {
        var service = new ExerciseProgressionService();
        var exercise = DefaultExerciseCatalog.FindById("ex-right-alternate-open")!;
        var progress = new ExerciseProgress
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            ExerciseId = exercise.Id,
            CurrentWorkingBpm = 80,
            ConsecutiveCleanRuns = 2
        };

        // Mistakes reset streak to 0 and keep BPM at 80
        var mistakeRun = service.EvaluateRun(TestUserId, exercise, progress, ExerciseSelfAssessment.WithMistakes, 80, 90);
        Assert.Equal(0, mistakeRun.ConsecutiveCleanRuns);
        Assert.False(mistakeRun.ShouldSuggestBpmIncrease);
        Assert.False(mistakeRun.ShouldSuggestBpmDecrease);
        Assert.Equal(80, mistakeRun.SuggestedBpm);
        Assert.Equal(AttemptOutcome.Incorrect, mistakeRun.Attempt.Outcome);

        // Build 2 clean runs again, then TooFast resets streak and recommends slowing down
        service.EvaluateRun(TestUserId, exercise, progress, ExerciseSelfAssessment.CleanAndEasy, 80, 90);
        service.EvaluateRun(TestUserId, exercise, progress, ExerciseSelfAssessment.CleanAndEasy, 80, 90);
        Assert.Equal(2, progress.ConsecutiveCleanRuns);

        var tooFastRun = service.EvaluateRun(TestUserId, exercise, progress, ExerciseSelfAssessment.TooFast, 80, 90);
        Assert.Equal(0, tooFastRun.ConsecutiveCleanRuns);
        Assert.False(tooFastRun.ShouldSuggestBpmIncrease);
        Assert.True(tooFastRun.ShouldSuggestBpmDecrease);
        Assert.Equal(75, tooFastRun.SuggestedBpm);
    }
}
