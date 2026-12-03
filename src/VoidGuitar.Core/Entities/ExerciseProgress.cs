using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// User's working tempo, clean streak, and practice totals for an <see cref="Exercise"/>.
/// </summary>
public sealed class ExerciseProgress
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string ExerciseId { get; set; } = string.Empty;
    public int CurrentWorkingBpm { get; set; } = 60;
    public int BestCleanBpm { get; set; }
    public int ConsecutiveCleanRuns { get; set; }
    public int TotalCompletions { get; set; }
    public int TotalPracticeSeconds { get; set; }
    public ExerciseSelfAssessment? LastAssessment { get; set; }
    public DateTimeOffset? LastPracticedAtUtc { get; set; }
}
