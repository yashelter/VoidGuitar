using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Curriculum topic in the 9-stage music theory & fretboard mastery roadmap.
/// </summary>
public sealed class TheoryTopic
{
    public string Id { get; set; } = string.Empty;
    public int StageOrder { get; set; }
    public TheoryCategory Category { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int EstimatedMinutes { get; set; } = 5;
    public List<TheoryExerciseType> SupportedExerciseTypes { get; set; } = [];
    public string? PrerequisiteTopicId { get; set; }
}
