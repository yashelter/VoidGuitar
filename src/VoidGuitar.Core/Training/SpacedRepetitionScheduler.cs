using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Training;

public sealed record SrsScheduleResult(
    int NewRepetitionStage,
    double NewEaseFactor,
    int IntervalDays,
    DateTimeOffset NextReviewAtUtc,
    bool WasResetForImmediateReview);

/// <summary>
/// Modified SM-2 / FSRS spaced-repetition scheduler (Spec 9, T2.5):
/// - Standard interval ladder: 1 -> 3 -> 7 -> 14 -> 30 days
/// - Adjusted by ease factor (derived from response time and hints used)
/// - Returns failed items to immediate review
/// - Strictly ignores LowConfidence / NoSignal / Skipped without penalizing memory
/// </summary>
public sealed class SpacedRepetitionScheduler
{
    public static IReadOnlyList<int> StandardIntervalLadderDays { get; } = [1, 3, 7, 14, 30];

    public const double MinEaseFactor = 1.3;
    public const double MaxEaseFactor = 3.0;
    public const double DefaultEaseFactor = 2.5;

    /// <summary>
    /// Computes the next review schedule given current stage, ease factor, outcome, response time, and hints used.
    /// </summary>
    public SrsScheduleResult CalculateNextSchedule(
        int currentStage,
        double currentEaseFactor,
        AttemptOutcome outcome,
        int responseTimeMs,
        int hintsUsed = 0,
        DateTimeOffset? nowUtc = null,
        int currentIntervalDays = 0)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var clampedEase = Math.Clamp(currentEaseFactor <= 0 ? DefaultEaseFactor : currentEaseFactor, MinEaseFactor, MaxEaseFactor);

        // Spec 10.5: LowConfidence / NoSignal / Skipped must not affect SRS stage or ease factor
        if (outcome is AttemptOutcome.LowConfidence or AttemptOutcome.NoSignal or AttemptOutcome.Skipped)
        {
            var preservedDays = currentStage > 0
                ? Math.Max(currentIntervalDays, GetLadderDaysForStage(currentStage))
                : 0;

            return new SrsScheduleResult(
                currentStage,
                clampedEase,
                preservedDays,
                now.AddDays(preservedDays),
                WasResetForImmediateReview: false);
        }

        // Mistake returns item to immediate review (stage 0, interval 0 days)
        if (outcome == AttemptOutcome.Incorrect)
        {
            var reducedEase = Math.Clamp(clampedEase - 0.20, MinEaseFactor, MaxEaseFactor);
            return new SrsScheduleResult(
                NewRepetitionStage: 0,
                NewEaseFactor: reducedEase,
                IntervalDays: 0,
                NextReviewAtUtc: now,
                WasResetForImmediateReview: true);
        }

        // Hints >= 4 means full shape/answer was revealed; do not graduate beyond stage 1 (1 day)
        if (hintsUsed >= 4)
        {
            var hintedEase = Math.Clamp(clampedEase - 0.15, MinEaseFactor, MaxEaseFactor);
            return new SrsScheduleResult(
                NewRepetitionStage: 1,
                NewEaseFactor: hintedEase,
                IntervalDays: 1,
                NextReviewAtUtc: now.AddDays(1),
                WasResetForImmediateReview: false);
        }

        // Determine quality adjustment from speed & hint count
        var easeDelta = (hintsUsed, responseTimeMs) switch
        {
            (0, <= 2000) => 0.10,
            (0, <= 4500) => 0.0,
            (0, _) => -0.05,
            (1, <= 3500) => -0.04,
            (1, _) => -0.08,
            _ => -0.12 // 2-3 hints
        };

        var newEase = Math.Clamp(clampedEase + easeDelta, MinEaseFactor, MaxEaseFactor);
        var nextStage = currentStage + 1;

        int intervalDays;
        if (nextStage <= StandardIntervalLadderDays.Count)
        {
            var baseDays = StandardIntervalLadderDays[nextStage - 1];
            // Keep exact 1/3/7/14/30 ladder on clean recalls; apply gentle compression if heavily hinted or low ease
            if (hintsUsed >= 2)
            {
                intervalDays = Math.Max(1, (int)Math.Round(baseDays * 0.6));
            }
            else if (newEase < 1.9 && nextStage >= 3)
            {
                intervalDays = Math.Max(1, (int)Math.Round(baseDays * (newEase / DefaultEaseFactor)));
            }
            else
            {
                intervalDays = baseDays;
            }
        }
        else
        {
            int prevDays = Math.Clamp(currentIntervalDays, 30, 180);
            intervalDays = Math.Clamp((int)Math.Round(prevDays * newEase), 30, 180);
        }

        return new SrsScheduleResult(
            NewRepetitionStage: nextStage,
            NewEaseFactor: newEase,
            IntervalDays: intervalDays,
            NextReviewAtUtc: now.AddDays(intervalDays),
            WasResetForImmediateReview: false);
    }

    /// <summary>
    /// Updates <see cref="ChordSkill"/> SRS schedule while respecting error-source isolation.
    /// </summary>
    public SrsScheduleResult UpdateChordSkill(
        ChordSkill skill,
        AttemptOutcome outcome,
        int responseTimeMs,
        int hintsUsed = 0,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var now = nowUtc ?? DateTimeOffset.UtcNow;

        var schedule = CalculateNextSchedule(
            skill.RepetitionStage,
            skill.EaseFactor,
            outcome,
            responseTimeMs,
            hintsUsed,
            now,
            skill.IntervalDays);

        if (outcome is AttemptOutcome.Correct or AttemptOutcome.Incorrect)
        {
            skill.RepetitionStage = schedule.NewRepetitionStage;
            skill.EaseFactor = schedule.NewEaseFactor;
            skill.IntervalDays = schedule.IntervalDays;
            skill.NextReviewAtUtc = schedule.NextReviewAtUtc;
            skill.LastPracticedAtUtc = now;
        }

        return schedule;
    }

    /// <summary>
    /// Updates <see cref="ChordTransitionSkill"/> SRS schedule cleanly without modifying unrelated chord recall skills.
    /// </summary>
    public SrsScheduleResult UpdateTransitionSkill(
        ChordTransitionSkill skill,
        AttemptOutcome outcome,
        int transitionTimeMs,
        int? rhythmOffsetMs = null,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var now = nowUtc ?? DateTimeOffset.UtcNow;

        // Rhythm lag is treated like extra response effort without breaking clean memory when transition succeeded
        var effectiveEffortMs = rhythmOffsetMs.HasValue
            ? transitionTimeMs + Math.Abs(rhythmOffsetMs.Value)
            : transitionTimeMs;

        var schedule = CalculateNextSchedule(
            skill.RepetitionStage,
            skill.EaseFactor,
            outcome,
            effectiveEffortMs,
            hintsUsed: 0,
            now,
            skill.IntervalDays);

        if (outcome is AttemptOutcome.Correct or AttemptOutcome.Incorrect)
        {
            skill.RepetitionStage = schedule.NewRepetitionStage;
            skill.EaseFactor = schedule.NewEaseFactor;
            skill.IntervalDays = schedule.IntervalDays;
            skill.NextReviewAtUtc = schedule.NextReviewAtUtc;
            skill.LastPracticedAtUtc = now;
        }

        return schedule;
    }

    /// <summary>
    /// Updates <see cref="TheorySkill"/> SRS schedule independently of chord skills.
    /// </summary>
    public SrsScheduleResult UpdateTheorySkill(
        TheorySkill skill,
        AttemptOutcome outcome,
        int responseTimeMs,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var now = nowUtc ?? DateTimeOffset.UtcNow;

        var schedule = CalculateNextSchedule(
            skill.RepetitionStage,
            skill.EaseFactor,
            outcome,
            responseTimeMs,
            hintsUsed: 0,
            now,
            skill.IntervalDays);

        if (outcome is AttemptOutcome.Correct or AttemptOutcome.Incorrect)
        {
            skill.RepetitionStage = schedule.NewRepetitionStage;
            skill.IntervalDays = schedule.IntervalDays;
            skill.EaseFactor = schedule.NewEaseFactor;
            skill.NextReviewAtUtc = schedule.NextReviewAtUtc;
            skill.LastPracticedAtUtc = now;
        }

        return schedule;
    }

    private static int GetLadderDaysForStage(int stage)
    {
        if (stage <= 0)
        {
            return 0;
        }

        return stage <= StandardIntervalLadderDays.Count
            ? StandardIntervalLadderDays[stage - 1]
            : 30;
    }
}
