using System.Text.Json;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Storage.Repositories;

/// <summary>
/// Single source of truth for incremental aggregate updates and full history recalculation
/// across ChordSkill, ChordTransitionSkill, TheorySkill, ExerciseProgress, and SongProgress.
/// </summary>
internal static class SkillAggregateCalculator
{
    public const int MinBpm = 20;
    public const int MaxBpm = 260;

    public static bool IsChordAttempt(PracticeAttempt attempt) =>
        !string.IsNullOrWhiteSpace(attempt.TargetChordId) &&
        string.IsNullOrWhiteSpace(attempt.FromChordId) &&
        string.IsNullOrWhiteSpace(attempt.ToChordId) &&
        attempt.ModuleType is PracticeModuleType.Chords or PracticeModuleType.DailyWorkout;

    public static bool IsTransitionAttempt(PracticeAttempt attempt) =>
        !string.IsNullOrWhiteSpace(attempt.FromChordId) &&
        !string.IsNullOrWhiteSpace(attempt.ToChordId);

    public static bool IsTheoryAttempt(PracticeAttempt attempt) =>
        !string.IsNullOrWhiteSpace(attempt.TheoryTopicId) &&
        attempt.ModuleType is PracticeModuleType.Theory or PracticeModuleType.DailyWorkout;

    public static bool IsExerciseAttempt(PracticeAttempt attempt) =>
        !string.IsNullOrWhiteSpace(attempt.ExerciseId) &&
        attempt.ModuleType is PracticeModuleType.Exercises or PracticeModuleType.DailyWorkout;

    public static bool IsSongAttempt(PracticeAttempt attempt) =>
        attempt.SongId.HasValue &&
        attempt.ModuleType is PracticeModuleType.Songs or PracticeModuleType.DailyWorkout;

    public static void ResetChordSkillAggregates(ChordSkill skill)
    {
        skill.SymbolKnowledge = 0;
        skill.RussianNameKnowledge = 0;
        skill.ShapeRecognition = 0;
        skill.ShapeRecall = 0;
        skill.AudioExecution = 0;
        skill.AverageResponseTimeMs = 0;
        skill.TotalAttempts = 0;
        skill.CorrectAttempts = 0;
        skill.ConsecutiveSuccesses = 0;
        skill.RepetitionStage = 0;
        skill.EaseFactor = 2.5;
        skill.IntervalDays = 0;
        skill.LastPracticedAtUtc = null;
        skill.NextReviewAtUtc = null;
    }

    public static void ApplyChordAttempt(ChordSkill skill, PracticeAttempt attempt)
    {
        if (attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
        {
            return;
        }

        var previousTotal = skill.TotalAttempts;
        skill.TotalAttempts++;
        skill.LastPracticedAtUtc = attempt.CreatedAtUtc;

        if (attempt.ResponseTimeMs > 0)
        {
            skill.AverageResponseTimeMs = previousTotal == 0
                ? attempt.ResponseTimeMs
                : ((skill.AverageResponseTimeMs * previousTotal) + attempt.ResponseTimeMs) / skill.TotalAttempts;
        }

        var isCorrect = attempt.Outcome == AttemptOutcome.Correct;
        if (isCorrect)
        {
            skill.CorrectAttempts++;
            skill.ConsecutiveSuccesses++;
        }
        else
        {
            skill.ConsecutiveSuccesses = 0;
        }

        var hintMultiplier = attempt.HintsUsed switch
        {
            <= 0 => 1.0,
            1 => 0.75,
            2 => 0.45,
            3 => 0.20,
            _ => -0.25
        };

        var recallDelta = isCorrect
            ? 0.25 * hintMultiplier
            : -0.15;

        var subMode = Enum.TryParse<ChordTrainerMode>(attempt.SubMode, ignoreCase: true, out var parsedMode)
            ? parsedMode
            : ChordTrainerMode.NameToChord;

        switch (subMode)
        {
            case ChordTrainerMode.NameToChord:
            case ChordTrainerMode.AdaptiveRandom:
                skill.ShapeRecall = Clamp01(skill.ShapeRecall + recallDelta);
                if (attempt.VerificationMethod == VerificationMethod.AudioVerified)
                {
                    var audioDelta = isCorrect ? 0.25 : -0.15;
                    skill.AudioExecution = Clamp01(skill.AudioExecution + audioDelta);
                }
                break;

            case ChordTrainerMode.ShapeToName:
                skill.ShapeRecognition = Clamp01(skill.ShapeRecognition + recallDelta);
                if (isCorrect && attempt.HintsUsed == 0)
                {
                    skill.SymbolKnowledge = Clamp01(skill.SymbolKnowledge + 0.08);
                }
                else if (!isCorrect)
                {
                    skill.SymbolKnowledge = Clamp01(skill.SymbolKnowledge - 0.05);
                }
                break;

            case ChordTrainerMode.RussianToSymbol:
                skill.SymbolKnowledge = Clamp01(skill.SymbolKnowledge + recallDelta);
                break;

            case ChordTrainerMode.SymbolToRussian:
                skill.RussianNameKnowledge = Clamp01(skill.RussianNameKnowledge + recallDelta);
                break;
        }
    }

    public static void ResetTransitionSkillAggregates(ChordTransitionSkill skill)
    {
        skill.TotalAttempts = 0;
        skill.SuccessfulAttempts = 0;
        skill.AudioVerifiedAttempts = 0;
        skill.MedianTransitionTimeMs = 0;
        skill.BestTransitionTimeMs = 0;
        skill.LastTransitionTimeMs = 0;
        skill.MaxCleanBpm = 0;
        skill.CurrentWorkingBpm = 60;
        skill.RepetitionStage = 0;
        skill.EaseFactor = 2.5;
        skill.IntervalDays = 0;
        skill.LastPracticedAtUtc = null;
        skill.NextReviewAtUtc = null;
    }

    public static void ApplyTransitionAttempt(
        ChordTransitionSkill skill,
        PracticeAttempt attempt,
        List<int> validTransitionTimes)
    {
        if (attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
        {
            return;
        }

        skill.TotalAttempts++;
        skill.LastPracticedAtUtc = attempt.CreatedAtUtc;

        if (attempt.Bpm is > 0)
        {
            skill.CurrentWorkingBpm = Math.Clamp(attempt.Bpm.Value, MinBpm, MaxBpm);
        }

        if (attempt.Outcome != AttemptOutcome.Correct)
        {
            return;
        }

        skill.SuccessfulAttempts++;
        if (attempt.VerificationMethod == VerificationMethod.AudioVerified)
        {
            skill.AudioVerifiedAttempts++;
        }

        if (attempt.Bpm is > 0)
        {
            skill.MaxCleanBpm = Math.Max(skill.MaxCleanBpm, Math.Clamp(attempt.Bpm.Value, MinBpm, MaxBpm));
        }

        var transitionMs = ResolveTransitionTimeMs(attempt);
        if (transitionMs is > 0)
        {
            skill.LastTransitionTimeMs = transitionMs.Value;
            skill.BestTransitionTimeMs = skill.BestTransitionTimeMs <= 0
                ? transitionMs.Value
                : Math.Min(skill.BestTransitionTimeMs, transitionMs.Value);

            validTransitionTimes.Add(transitionMs.Value);
            skill.MedianTransitionTimeMs = ComputeMedian(validTransitionTimes);
        }
    }

    public static int? ResolveTransitionTimeMs(PracticeAttempt attempt)
    {
        if (attempt.TransitionTimeMs is > 0)
        {
            return attempt.TransitionTimeMs.Value;
        }

        return attempt.ResponseTimeMs > 0 ? attempt.ResponseTimeMs : null;
    }

    public static double ComputeMedian(IReadOnlyList<int> values)
    {
        if (values.Count == 0)
        {
            return 0.0;
        }

        var sorted = values.OrderBy(v => v).ToArray();
        var mid = sorted.Length / 2;

        return sorted.Length % 2 == 1
            ? sorted[mid]
            : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }

    public static void ResetTheorySkillAggregates(TheorySkill skill, bool preserveSkipped)
    {
        skill.Status = preserveSkipped && skill.Status == TheoryTopicStatus.Skipped
            ? TheoryTopicStatus.Skipped
            : TheoryTopicStatus.NotStarted;
        skill.MasteryScore = 0;
        skill.TotalAttempts = 0;
        skill.CorrectAttempts = 0;
        skill.AverageResponseTimeMs = 0;
        skill.RepetitionStage = 0;
        skill.LastPracticedAtUtc = null;
        skill.NextReviewAtUtc = null;
    }

    public static void ApplyTheoryAttempt(TheorySkill skill, PracticeAttempt attempt)
    {
        if (attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
        {
            return;
        }

        var previousAttempts = skill.TotalAttempts;
        skill.TotalAttempts++;
        skill.LastPracticedAtUtc = attempt.CreatedAtUtc;

        if (attempt.ResponseTimeMs > 0)
        {
            skill.AverageResponseTimeMs = previousAttempts == 0
                ? attempt.ResponseTimeMs
                : ((skill.AverageResponseTimeMs * previousAttempts) + attempt.ResponseTimeMs) / skill.TotalAttempts;
        }

        if (attempt.Outcome == AttemptOutcome.Correct)
        {
            var score = Math.Clamp(TryReadDoubleDetail(attempt.DetailsJson, "score") ?? 1.0, 0.0, 1.0);
            skill.CorrectAttempts++;
            skill.MasteryScore = Clamp01(skill.MasteryScore + (0.20 * score));
        }
        else
        {
            skill.MasteryScore = Clamp01(skill.MasteryScore - 0.10);
        }

        skill.Status = skill.MasteryScore >= 0.80 && skill.CorrectAttempts >= 3
            ? TheoryTopicStatus.Completed
            : TheoryTopicStatus.InProgress;
    }

    public static void ResetExerciseProgressAggregates(ExerciseProgress progress, int defaultStartBpm)
    {
        progress.CurrentWorkingBpm = Math.Clamp(defaultStartBpm > 0 ? defaultStartBpm : 60, MinBpm, MaxBpm);
        progress.BestCleanBpm = 0;
        progress.ConsecutiveCleanRuns = 0;
        progress.TotalCompletions = 0;
        progress.TotalPracticeSeconds = 0;
        progress.LastAssessment = null;
        progress.LastPracticedAtUtc = null;
    }

    public static void ApplyExerciseAttempt(ExerciseProgress progress, PracticeAttempt attempt, int defaultStartBpm)
    {
        if (attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
        {
            return;
        }

        if (progress.CurrentWorkingBpm <= 0)
        {
            progress.CurrentWorkingBpm = Math.Clamp(defaultStartBpm > 0 ? defaultStartBpm : 60, MinBpm, MaxBpm);
        }

        var assessment = Enum.TryParse<ExerciseSelfAssessment>(attempt.SubMode, ignoreCase: true, out var parsed)
            ? parsed
            : attempt.Outcome == AttemptOutcome.Correct
                ? ExerciseSelfAssessment.CleanAndEasy
                : ExerciseSelfAssessment.WithMistakes;

        progress.TotalCompletions++;
        progress.TotalPracticeSeconds += Math.Max(0, attempt.ResponseTimeMs) / 1000;
        progress.LastAssessment = assessment;
        progress.LastPracticedAtUtc = attempt.CreatedAtUtc;

        var practicedBpm = attempt.Bpm is > 0
            ? Math.Clamp(attempt.Bpm.Value, MinBpm, MaxBpm)
            : progress.CurrentWorkingBpm;

        if (assessment == ExerciseSelfAssessment.CleanAndEasy)
        {
            if (practicedBpm >= progress.CurrentWorkingBpm)
            {
                progress.ConsecutiveCleanRuns++;
                progress.BestCleanBpm = Math.Max(progress.BestCleanBpm, practicedBpm);
            }
        }
        else
        {
            progress.ConsecutiveCleanRuns = 0;
        }
    }

    public static void ResetSongProgressAggregates(SongProgress progress)
    {
        progress.Status = SongLearningStatus.WantToLearn;
        progress.CurrentTempoPercent = 100;
        progress.BestTempoPercent = 0;
        progress.TotalPracticeSeconds = 0;
        progress.PlaythroughCount = 0;
        progress.LastPracticedAtUtc = null;
    }

    public static void ApplySongAttempt(SongProgress progress, PracticeAttempt attempt, int? songOriginalBpm)
    {
        if (attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
        {
            return;
        }

        progress.PlaythroughCount++;
        progress.TotalPracticeSeconds += Math.Max(0, attempt.ResponseTimeMs) / 1000;
        progress.LastPracticedAtUtc = attempt.CreatedAtUtc;

        var tempoPercent = ResolveSongTempoPercent(attempt, songOriginalBpm);
        if (tempoPercent.HasValue)
        {
            progress.CurrentTempoPercent = tempoPercent.Value;
            if (attempt.Outcome == AttemptOutcome.Correct)
            {
                progress.BestTempoPercent = Math.Max(progress.BestTempoPercent, tempoPercent.Value);
            }
        }

        if (progress.Status == SongLearningStatus.WantToLearn)
        {
            progress.Status = SongLearningStatus.Learning;
        }

        if (attempt.Outcome == AttemptOutcome.Correct)
        {
            if (progress.BestTempoPercent >= 100 && progress.Status < SongLearningStatus.CanPlayOriginalTempo)
            {
                progress.Status = SongLearningStatus.CanPlayOriginalTempo;
            }
            else if (progress.BestTempoPercent > 0 && progress.Status < SongLearningStatus.CanPlaySlowly)
            {
                progress.Status = SongLearningStatus.CanPlaySlowly;
            }
        }
    }

    private static int? ResolveSongTempoPercent(PracticeAttempt attempt, int? songOriginalBpm)
    {
        var fromDetails = TryReadIntDetail(attempt.DetailsJson, "tempoPercent");
        if (fromDetails is > 0)
        {
            return Math.Clamp(fromDetails.Value, 25, 150);
        }

        if (attempt.Bpm is > 0 && songOriginalBpm is > 0)
        {
            var computed = (int)Math.Round(attempt.Bpm.Value * 100.0 / songOriginalBpm.Value);
            return Math.Clamp(computed, 25, 150);
        }

        return null;
    }

    private static double? TryReadDoubleDetail(string? detailsJson, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(detailsJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(detailsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty(propertyName, out var prop) &&
                prop.TryGetDouble(out var value))
            {
                return value;
            }
        }
        catch (JsonException)
        {
            // Ignore malformed custom metadata without failing practice logging
        }

        return null;
    }

    private static int? TryReadIntDetail(string? detailsJson, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(detailsJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(detailsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty(propertyName, out var prop) &&
                prop.TryGetInt32(out var value))
            {
                return value;
            }
        }
        catch (JsonException)
        {
            // Ignore malformed custom metadata without failing practice logging
        }

        return null;
    }

    private static double Clamp01(double value) => Math.Clamp(value, 0.0, 1.0);
}
