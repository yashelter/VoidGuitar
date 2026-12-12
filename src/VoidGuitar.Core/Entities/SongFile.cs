namespace VoidGuitar.Core.Entities;

/// <summary>
/// Attached Guitar Pro or MusicXML tablature file associated with a <see cref="Song"/>.
/// </summary>
public sealed class SongFile
{
    public Guid Id { get; set; }
    public Guid SongId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string FileExtension { get; set; } = string.Empty;
    public byte[]? Content { get; set; }
    public string StoragePath { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string? ContentHashSha256 { get; set; }
    public int? DetectedTempoBpm { get; set; }
    public string? DetectedTimeSignature { get; set; }
    public int TotalBars { get; set; }
    public int TrackCount { get; set; }
    public DateTimeOffset ImportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
