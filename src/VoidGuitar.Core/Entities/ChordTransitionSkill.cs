namespace VoidGuitar.Core.Entities;

/// <summary>
/// Directed chord-to-chord transition skill profile (A -> B tracked separately from B -> A).
/// </summary>
public sealed class ChordTransitionSkill
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string FromChordId { get; set; } = string.Empty;
    public string ToChordId { get; set; } = string.Empty;
    public int TotalAttempts { get; set; }
    public int SuccessfulAttempts { get; set; }
    public int AudioVerifiedAttempts { get; set; }
    public double MedianTransitionTimeMs { get; set; }
    public double BestTransitionTimeMs { get; set; }
    public double LastTransitionTimeMs { get; set; }
    public int MaxCleanBpm { get; set; }
    public int CurrentWorkingBpm { get; set; } = 60;
    public int RepetitionStage { get; set; }
    public double EaseFactor { get; set; } = 2.5;
    public int IntervalDays { get; set; }
    public DateTimeOffset? LastPracticedAtUtc { get; set; }
    public DateTimeOffset? NextReviewAtUtc { get; set; }

    public double SuccessRate =>
        TotalAttempts > 0 ? (double)SuccessfulAttempts / TotalAttempts : 0.0;
}
