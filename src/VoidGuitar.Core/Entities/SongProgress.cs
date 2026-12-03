using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Aggregated practice progress for a <see cref="Song"/>.
/// </summary>
public sealed class SongProgress
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid SongId { get; set; }
    public SongLearningStatus Status { get; set; } = SongLearningStatus.WantToLearn;
    public int CurrentTempoPercent { get; set; } = 100;
    public int BestTempoPercent { get; set; }
    public int TotalPracticeSeconds { get; set; }
    public int PlaythroughCount { get; set; }
    public DateTimeOffset? LastPracticedAtUtc { get; set; }
}
