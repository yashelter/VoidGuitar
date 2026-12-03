using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Bounded practice session within a training module or daily workout.
/// </summary>
public sealed class PracticeSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public PracticeModuleType ModuleType { get; set; }
    public string? ModeName { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAtUtc { get; set; }
    public int ActiveDurationSeconds { get; set; }
    public int TotalAttempts { get; set; }
    public int SuccessfulAttempts { get; set; }
    public Guid? PracticePlanId { get; set; }
    public string? Notes { get; set; }
}
