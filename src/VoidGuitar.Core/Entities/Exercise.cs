using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Structured note/chord step inside a technical <see cref="Exercise"/> pattern.
/// </summary>
public sealed record ExerciseStep(
    int StepIndex,
    int StringNumber,
    int Fret,
    FingerNumber Finger = FingerNumber.None,
    string? ChordSymbol = null,
    string DurationCode = "1/8",
    bool IsAccent = false,
    bool IsMuted = false,
    string? TechniqueHint = null);

/// <summary>
/// Technical guitar exercise across 5 practice categories (Spec 8.1).
/// </summary>
public sealed class Exercise
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public ExerciseCategory Category { get; set; }
    public int Difficulty { get; set; } = 1;
    public int RecommendedStartBpm { get; set; } = 60;
    public int TargetBpm { get; set; } = 110;
    public int RecommendedDurationSeconds { get; set; } = 120;
    public string TimeSignature { get; set; } = "4/4";
    public string PatternNotation { get; set; } = string.Empty;
    public List<ExerciseStep> Steps { get; set; } = [];
    public string VerificationCriteria { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}
