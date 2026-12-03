using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Saved bar range (A-B loop / problematic fragment) within a <see cref="Song"/>.
/// </summary>
public sealed class SongSection
{
    public Guid Id { get; set; }
    public Guid SongId { get; set; }
    public string Name { get; set; } = string.Empty;
    public SongSectionKind Kind { get; set; } = SongSectionKind.Problematic;
    public int StartBar { get; set; } = 1;
    public int EndBar { get; set; } = 4;
    public int CurrentBpm { get; set; } = 70;
    public int TargetBpm { get; set; } = 120;
    public double MasteryScore { get; set; }
    public List<string> ChordSymbols { get; set; } = [];
    public DateTimeOffset? LastPracticedAtUtc { get; set; }
}
