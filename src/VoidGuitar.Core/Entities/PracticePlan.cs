using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Individual scheduled block within a generated daily <see cref="PracticePlan"/>.
/// </summary>
public sealed class PracticePlanBlock
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int OrderIndex { get; set; }
    public PracticeModuleType ModuleType { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int DurationMinutes { get; set; }
    public List<string> TargetItemIds { get; set; } = [];
    public Guid? TargetSongId { get; set; }
    public Guid? TargetSongSectionId { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsSkipped { get; set; }
}

/// <summary>
/// Generated adaptive daily workout plan ("Тренировка на сегодня").
/// </summary>
public sealed class PracticePlan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public DateOnly PlanDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public int PlannedDurationMinutes { get; set; } = 20;
    public PracticePlanStatus Status { get; set; } = PracticePlanStatus.Planned;
    public List<PracticePlanBlock> Blocks { get; set; } = [];
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }
}
