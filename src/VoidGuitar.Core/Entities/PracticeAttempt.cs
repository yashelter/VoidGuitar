using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Immutable event log entry representing a single training attempt.
/// Uses client-generated <see cref="Id"/> for idempotent storage and cross-device sync.
/// </summary>
public sealed class PracticeAttempt
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid? PracticeSessionId { get; set; }
    public PracticeModuleType ModuleType { get; set; }
    public string? SubMode { get; set; }
    public string? TargetChordId { get; set; }
    public string? FromChordId { get; set; }
    public string? ToChordId { get; set; }
    public string? TheoryTopicId { get; set; }
    public string? ExerciseId { get; set; }
    public Guid? SongId { get; set; }
    public Guid? SongSectionId { get; set; }
    public AttemptOutcome Outcome { get; set; }
    public VerificationMethod VerificationMethod { get; set; }
    public int HintsUsed { get; set; }
    public int ResponseTimeMs { get; set; }
    public int? TransitionTimeMs { get; set; }
    public int? Bpm { get; set; }
    public int? RhythmOffsetMs { get; set; }
    public double? AudioConfidence { get; set; }
    public string? DetailsJson { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool IsSynced { get; set; }
    public DateTimeOffset? SyncedAtUtc { get; set; }
}
