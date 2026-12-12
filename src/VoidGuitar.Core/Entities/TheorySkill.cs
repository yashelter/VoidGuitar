using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// User's progress and spaced-repetition state for a single <see cref="TheoryTopic"/>.
/// Stored and updated completely independently of chord skills.
/// </summary>
public sealed class TheorySkill
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string TheoryTopicId { get; set; } = string.Empty;
    public TheoryTopicStatus Status { get; set; } = TheoryTopicStatus.NotStarted;
    public double MasteryScore { get; set; }
    public int TotalAttempts { get; set; }
    public int CorrectAttempts { get; set; }
    public double AverageResponseTimeMs { get; set; }
    public string CoveredItemsJson { get; set; } = "[]";
    public double EaseFactor { get; set; } = 2.5;
    public int IntervalDays { get; set; }
    public int RepetitionStage { get; set; }
    public DateTimeOffset? LastPracticedAtUtc { get; set; }
    public DateTimeOffset? NextReviewAtUtc { get; set; }

    public double AccuracyRate =>
        TotalAttempts > 0 ? (double)CorrectAttempts / TotalAttempts : 0.0;
}
