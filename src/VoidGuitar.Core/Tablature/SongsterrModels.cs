namespace VoidGuitar.Core.Tablature;

/// <summary>
/// Metadata for a single track returned by Songsterr search or metadata APIs.
/// </summary>
public sealed class SongsterrTrackMeta
{
    public int Index { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Instrument { get; init; } = string.Empty;
    public int InstrumentId { get; init; }
    public IReadOnlyList<int> Tuning { get; init; } = [];
    public int Difficulty { get; init; }
    public bool IsVocalTrack { get; init; }
    public bool IsEmpty { get; init; }
    public bool IsPercussion =>
        InstrumentId == 1024
        || Instrument.Contains("drum", StringComparison.OrdinalIgnoreCase)
        || Instrument.Contains("percussion", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Search result item returned by Songsterr's public search endpoint.
/// </summary>
public sealed class SongsterrSearchItem
{
    public long SongId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public bool HasChords { get; init; }
    public bool HasPlayer { get; init; }
    public int DefaultTrack { get; init; }
    public int PopularTrack { get; init; }
    public IReadOnlyList<SongsterrTrackMeta> Tracks { get; init; } = [];

    public string SongUrl => $"https://www.songsterr.com/a/wsa/tab-s{SongId}";
}

/// <summary>
/// Full song metadata and active revision info from Songsterr's meta endpoint.
/// </summary>
public sealed class SongsterrSongMeta
{
    public long SongId { get; init; }
    public long RevisionId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string Image { get; init; } = string.Empty;
    public int DefaultTrack { get; init; }
    public int PopularTrack { get; init; }
    public IReadOnlyList<SongsterrTrackMeta> Tracks { get; init; } = [];

    public string SourceUrl => $"https://www.songsterr.com/a/wsa/tab-s{SongId}";
}

/// <summary>
/// Result of importing a Songsterr song into an offline Guitar Pro (.gp) file.
/// </summary>
public sealed class SongsterrImportResult
{
    public long SongId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string SourceUrl { get; init; } = string.Empty;
    public byte[] GpBytes { get; init; } = [];
    public string FileName { get; init; } = string.Empty;
    public TablatureMetadata Metadata { get; init; } = new();
    public IReadOnlyList<SongsterrTrackMeta> IncludedTracks { get; init; } = [];
}

/// <summary>
/// Service for searching Songsterr tabs and importing them as offline Guitar Pro (.gp) files.
/// </summary>
public interface ISongsterrImportService
{
    bool TryExtractSongId(string inputUrlOrId, out long songId);

    Task<IReadOnlyList<SongsterrSearchItem>> SearchAsync(
        string query,
        CancellationToken ct = default);

    Task<SongsterrSongMeta> GetSongMetadataAsync(
        long songId,
        CancellationToken ct = default);

    Task<SongsterrImportResult> ImportSongAsync(
        long songId,
        IReadOnlyList<int>? selectedTrackIndices = null,
        CancellationToken ct = default);
}
