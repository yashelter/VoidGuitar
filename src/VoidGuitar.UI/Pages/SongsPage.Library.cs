using System.Globalization;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Music;
using VoidGuitar.UI.Tablature;

namespace VoidGuitar.UI.Pages;

public sealed partial class SongsPage
{
    private const int SUNSET_COUNT = 8;
    private const int RECENT_COUNT = 3;
    private enum LibraryOrder { Recent, Title, Artist, Difficulty, Tempo }

    private LibraryOrder _libraryOrder;
    private int _recentIndex;
    private Guid? _detailsId;
    private readonly HashSet<string> _failedCovers = new();

    private bool IsWebLibrary => IsDesktopWeb && _activeTab == SongsTab.Library;
    private int FilterCount => (_instrumentFilter.Length > 0 ? 1 : 0)
        + (_tuningFilter.Length > 0 ? 1 : 0) + (_soloFilter.Length > 0 ? 1 : 0) + (_difficultyFilter > 0 ? 1 : 0);

    private void ClearFilters()
    {
        _instrumentFilter = _tuningFilter = _soloFilter = string.Empty;
        _difficultyFilter = 0;
    }

    private void ResetLibrary()
    {
        ClearFilters();
        _statusFilter = null;
        _searchQuery = string.Empty;
        _recentIndex = 0;
    }

    private static DateTimeOffset LastPlayed(DesktopPlayerPreview? preview) =>
        DateTimeOffset.TryParse(preview?.Updated, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset date)
            ? date : DateTimeOffset.MinValue;

    private DateTimeOffset LastPlayed(Song song) =>
        song.Files.Select(file => LastPlayed(Preview(file))).DefaultIfEmpty().Max();

    private IEnumerable<Song> SortLibrary(IEnumerable<Song> songs) => _libraryOrder switch
    {
        LibraryOrder.Title => songs.OrderBy(song => song.Title, StringComparer.CurrentCultureIgnoreCase),
        LibraryOrder.Artist => songs.OrderBy(song => song.Artist, StringComparer.CurrentCultureIgnoreCase),
        LibraryOrder.Difficulty => songs.OrderBy(song => song.Difficulty),
        LibraryOrder.Tempo => songs.OrderBy(song => LibraryTempo(song, LibraryFile(song))),
        _ => songs.OrderByDescending(LastPlayed).ThenByDescending(song => song.UpdatedAtUtc)
    };

    private SongFile? LibraryFile(Song song) =>
        OrderedFiles(song).FirstOrDefault(file => MatchesFile(file, song));

    private static int LibraryTempo(Song song, SongFile? file) =>
        file?.DetectedTempoBpm is > 0 and int tempo ? tempo : song.OriginalBpm;

    private static string CountLabel(int count, string one, string few, string many)
    {
        string noun = count % 100 is >= 11 and <= 14 ? many : (count % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many
        };
        return $"{count} {noun}";
    }

    private static string Sunset(int index) => $"_content/VoidGuitar.UI/sunsets/{index % SUNSET_COUNT}.webp";

    private string? Cover(Song song)
    {
        string? path = song.CoverImagePath;
        if (string.IsNullOrWhiteSpace(path) || _failedCovers.Contains(path))
        {
            return null;
        }

        return path.StartsWith("_content/", StringComparison.Ordinal) || path.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
            ? path : TryGetSafeExternalUrl(path);
    }

    private string ShortTuning(Song song, SongFile? file)
    {
        string id = file is not null && _fileInfo.TryGetValue(file.Id, out DesktopLibraryFileInfo? info)
            ? info.TuningId : song.TuningId;
        if (id.StartsWith("midi:", StringComparison.Ordinal))
        {
            return id[5..];
        }

        return id == Tuning.Standard.Id ? "E Standard" : Tuning.FindById(id).Name.Split(" (")[0];
    }
}
