using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Training;

public sealed class ExerciseRunEvaluation
{
    public required ExerciseProgress UpdatedProgress { get; init; }
    public required PracticeAttempt Attempt { get; init; }
    public int ConsecutiveCleanRuns { get; init; }
    public bool ShouldSuggestBpmIncrease { get; init; }
    public bool ShouldSuggestBpmDecrease { get; init; }
    public int SuggestedBpm { get; init; }
    public string RecommendationMessage { get; init; } = string.Empty;
}

/// <summary>
/// Manages technical exercise streaks and safe BPM progression (Spec 8.4):
/// requires at least 3 consecutive clean runs before suggesting a tempo increase.
/// </summary>
public sealed class ExerciseProgressionService
{
    public const int DefaultRequiredCleanStreak = 3;
    public const int DefaultBpmStep = 5;
    public const int MinBpm = 20;
    public const int MaxBpm = 260;

    public int RequiredCleanStreak { get; }
    public int BpmStep { get; }

    public ExerciseProgressionService(
        int requiredCleanStreak = DefaultRequiredCleanStreak,
        int bpmStep = DefaultBpmStep)
    {
        if (requiredCleanStreak < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(requiredCleanStreak), "Required streak must be >= 1.");
        }

        if (bpmStep < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(bpmStep), "BPM step must be >= 1.");
        }

        RequiredCleanStreak = requiredCleanStreak;
        BpmStep = bpmStep;
    }

    public ExerciseRunEvaluation EvaluateRun(
        Guid userId,
        Exercise exercise,
        ExerciseProgress progress,
        ExerciseSelfAssessment assessment,
        int practicedBpm,
        int durationSeconds,
        VerificationMethod verificationMethod = VerificationMethod.ManualConfirmation,
        Guid? sessionId = null,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(exercise);
        ArgumentNullException.ThrowIfNull(progress);

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var clampedBpm = Math.Clamp(practicedBpm, MinBpm, MaxBpm);

        if (progress.CurrentWorkingBpm <= 0)
        {
            progress.CurrentWorkingBpm = Math.Clamp(exercise.RecommendedStartBpm, MinBpm, MaxBpm);
        }

        progress.TotalCompletions++;
        progress.TotalPracticeSeconds += Math.Max(0, durationSeconds);
        progress.LastAssessment = assessment;
        progress.LastPracticedAtUtc = now;

        var suggestIncrease = false;
        var suggestDecrease = false;
        var suggestedBpm = progress.CurrentWorkingBpm;
        string message;

        switch (assessment)
        {
            case ExerciseSelfAssessment.CleanAndEasy:
                if (clampedBpm >= progress.CurrentWorkingBpm)
                {
                    progress.ConsecutiveCleanRuns++;
                    progress.BestCleanBpm = Math.Max(progress.BestCleanBpm, clampedBpm);
                }

                if (progress.ConsecutiveCleanRuns >= RequiredCleanStreak && progress.CurrentWorkingBpm < MaxBpm)
                {
                    suggestIncrease = true;
                    suggestedBpm = Math.Min(MaxBpm, progress.CurrentWorkingBpm + BpmStep);
                    message = $"Отличная серия ({progress.ConsecutiveCleanRuns} чистых подхода подряд)! Рекомендуем поднять темп с {progress.CurrentWorkingBpm} до {suggestedBpm} BPM.";
                }
                else
                {
                    var remaining = Math.Max(0, RequiredCleanStreak - progress.ConsecutiveCleanRuns);
                    message = remaining > 0
                        ? $"Чисто ({progress.ConsecutiveCleanRuns}/{RequiredCleanStreak}). Для безопасного повышения темпа закрепите ещё {remaining}."
                        : $"Устойчивое выполнение на {progress.CurrentWorkingBpm} BPM.";
                }
                break;

            case ExerciseSelfAssessment.WithMistakes:
                progress.ConsecutiveCleanRuns = 0;
                suggestedBpm = progress.CurrentWorkingBpm;
                message = $"Были ошибки — остаёмся на {progress.CurrentWorkingBpm} BPM и сбрасываем серию для закрепления чистоты.";
                break;

            case ExerciseSelfAssessment.TooFast:
                progress.ConsecutiveCleanRuns = 0;
                suggestDecrease = progress.CurrentWorkingBpm > MinBpm;
                suggestedBpm = Math.Max(MinBpm, clampedBpm - BpmStep);
                message = suggestDecrease
                    ? $"Темп великоват — снизьте до {suggestedBpm} BPM ради контроля и расслабленности."
                    : $"Оставайтесь на минимальном темпе {MinBpm} BPM.";
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(assessment));
        }

        var attempt = new PracticeAttempt
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            PracticeSessionId = sessionId,
            ModuleType = PracticeModuleType.Exercises,
            SubMode = assessment.ToString(),
            ExerciseId = exercise.Id,
            Outcome = assessment == ExerciseSelfAssessment.CleanAndEasy
                ? AttemptOutcome.Correct
                : AttemptOutcome.Incorrect,
            VerificationMethod = verificationMethod,
            ResponseTimeMs = Math.Max(0, durationSeconds) * 1000,
            Bpm = clampedBpm,
            CreatedAtUtc = now
        };

        return new ExerciseRunEvaluation
        {
            UpdatedProgress = progress,
            Attempt = attempt,
            ConsecutiveCleanRuns = progress.ConsecutiveCleanRuns,
            ShouldSuggestBpmIncrease = suggestIncrease,
            ShouldSuggestBpmDecrease = suggestDecrease,
            SuggestedBpm = suggestedBpm,
            RecommendationMessage = message
        };
    }

    /// <summary>
    /// Applies an accepted tempo change and resets the consecutive clean streak for the new tempo.
    /// </summary>
    public void ApplySuggestedBpm(ExerciseProgress progress, int newBpm)
    {
        ArgumentNullException.ThrowIfNull(progress);
        progress.CurrentWorkingBpm = Math.Clamp(newBpm, MinBpm, MaxBpm);
        progress.ConsecutiveCleanRuns = 0;
    }
}
