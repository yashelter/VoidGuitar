using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Song entry in the learner's personal repertoire library.
/// </summary>
public sealed class Song
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string? Genre { get; set; }
    public string? CoverImagePath { get; set; }
    public int OriginalBpm { get; set; } = 120;
    public int CurrentPracticeBpm { get; set; } = 80;
    public string TuningId { get; set; } = "standard";
    public int CapoFret { get; set; }
    public int Difficulty { get; set; } = 1;
    public SongLearningStatus Status { get; set; } = SongLearningStatus.WantToLearn;
    public List<string> ChordSymbols { get; set; } = [];
    public string? Notes { get; set; }
    public RepertoireEntry? Repertoire { get; set; }
    public string? ExternalUrl { get; set; }
    public bool IsBuiltInDemo { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<SongFile> Files { get; set; } = [];
    public List<SongSection> Sections { get; set; } = [];
}
