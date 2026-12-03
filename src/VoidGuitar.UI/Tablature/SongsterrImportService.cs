using System.Text.RegularExpressions;
using VoidGuitar.Core.Tablature;

namespace VoidGuitar.UI.Tablature;

/// <summary>
/// Orchestrates Songsterr search, metadata retrieval, CloudFront track download,
/// AlphaTab GP7 conversion, and local metadata parsing.
/// </summary>
public sealed partial class SongsterrImportService : ISongsterrImportService
{
    private readonly SongsterrApiClient _apiClient;
    private readonly ITablatureParserService _parserService;
    private readonly SongsterrToAlphaTabScoreMapper _mapper;

    public SongsterrImportService(
        SongsterrApiClient apiClient,
        ITablatureParserService parserService,
        SongsterrToAlphaTabScoreMapper? mapper = null)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _parserService = parserService ?? throw new ArgumentNullException(nameof(parserService));
        _mapper = mapper ?? new SongsterrToAlphaTabScoreMapper();
    }

    public bool TryExtractSongId(string inputUrlOrId, out long songId)
    {
        songId = 0;
        if (string.IsNullOrWhiteSpace(inputUrlOrId))
        {
            return false;
        }

        var trimmed = inputUrlOrId.Trim();

        if (long.TryParse(trimmed, out var rawId) && rawId > 0)
        {
            songId = rawId;
            return true;
        }

        var shortTokenMatch = ShortTokenRegex().Match(trimmed);
        if (shortTokenMatch.Success && long.TryParse(shortTokenMatch.Groups[1].Value, out var tokenId) && tokenId > 0)
        {
            songId = tokenId;
            return true;
        }

        var urlMatch = SongsterrUrlRegex().Match(trimmed);
        if (urlMatch.Success && long.TryParse(urlMatch.Groups[1].Value, out var urlId) && urlId > 0)
        {
            songId = urlId;
            return true;
        }

        return false;
    }

    public Task<IReadOnlyList<SongsterrSearchItem>> SearchAsync(
        string query,
        CancellationToken ct = default)
        => _apiClient.SearchAsync(query, ct);

    public Task<SongsterrSongMeta> GetSongMetadataAsync(
        long songId,
        CancellationToken ct = default)
        => _apiClient.GetSongMetadataAsync(songId, ct);

    public async Task<SongsterrImportResult> ImportSongAsync(
        long songId,
        IReadOnlyList<int>? selectedTrackIndices = null,
        CancellationToken ct = default)
    {
        var meta = await _apiClient.GetSongMetadataAsync(songId, ct);
        var tracksToFetch = ResolveTracksToImport(meta, selectedTrackIndices);

        if (tracksToFetch.Count == 0)
        {
            throw new SongsterrApiException("В этой композиции нет непустых инструментальных дорожек для импорта.");
        }

        var fetchTasks = tracksToFetch.Select(async track =>
        {
            var data = await _apiClient.GetTrackDataAsync(meta.SongId, meta.RevisionId, meta.Image, track.Index, ct);
            return (Meta: track, Data: data);
        });

        var fetchedTracks = await Task.WhenAll(fetchTasks);
        var nonEmptyTracks = fetchedTracks
            .Where(t => t.Data.Measures.Count > 0)
            .ToList();

        if (nonEmptyTracks.Count == 0)
        {
            throw new SongsterrApiException("Загруженные дорожки Songsterr не содержат тактов табулатуры.");
        }

        var score = _mapper.MapToScore(meta, nonEmptyTracks);
        var gpBytes = _mapper.ExportToGpBytes(score);

        if (gpBytes.Length == 0)
        {
            throw new SongsterrApiException("Не удалось сформировать файл Guitar Pro (.gp) из данных Songsterr.");
        }

        var fileName = BuildSafeFileName(meta);
        var parsedMetadata = await _parserService.ParseAsync(gpBytes, fileName, ct);

        return new SongsterrImportResult
        {
            SongId = meta.SongId,
            Title = string.IsNullOrWhiteSpace(parsedMetadata.Title) ? meta.Title : parsedMetadata.Title,
            Artist = string.IsNullOrWhiteSpace(parsedMetadata.Artist) ? meta.Artist : parsedMetadata.Artist,
            SourceUrl = meta.SourceUrl,
            GpBytes = gpBytes,
            FileName = fileName,
            Metadata = parsedMetadata,
            IncludedTracks = nonEmptyTracks.Select(t => t.Meta).ToList()
        };
    }

    private static List<SongsterrTrackMeta> ResolveTracksToImport(
        SongsterrSongMeta meta,
        IReadOnlyList<int>? selectedTrackIndices)
    {
        if (meta.Tracks.Count == 0)
        {
            return [];
        }

        if (selectedTrackIndices is { Count: > 0 })
        {
            var selectedSet = selectedTrackIndices.ToHashSet();
            var explicitTracks = meta.Tracks
                .Where(t => selectedSet.Contains(t.Index) && !t.IsEmpty)
                .ToList();

            if (explicitTracks.Count > 0)
            {
                return explicitTracks;
            }
        }

        var instrumental = meta.Tracks
            .Where(t => !t.IsEmpty && !t.IsVocalTrack)
            .ToList();

        if (instrumental.Count > 0)
        {
            return instrumental;
        }

        return meta.Tracks.Where(t => !t.IsEmpty).ToList();
    }

    private static string BuildSafeFileName(SongsterrSongMeta meta)
    {
        var rawBase = string.IsNullOrWhiteSpace(meta.Artist)
            ? meta.Title
            : $"{meta.Artist} - {meta.Title}";

        if (string.IsNullOrWhiteSpace(rawBase))
        {
            return $"songsterr-{meta.SongId}.gp";
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(rawBase
            .Trim()
            .Select(c => invalidChars.Contains(c) ? '_' : c)
            .ToArray());

        return $"{sanitized}.gp";
    }

    [GeneratedRegex(@"^s(\d+)(?:t\d+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ShortTokenRegex();

    [GeneratedRegex(@"(?:^|[-/])s(\d+)(?:t\d+)?(?:$|[/?#&])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SongsterrUrlRegex();
}
