namespace VoidGuitar.UI.State;

/// <summary>
/// Describes a top-level navigation destination in VoidGuitar.
/// </summary>
public sealed record NavigationItem(
    string Route,
    string Href,
    string Title,
    string CompactTitle,
    string IconKey,
    bool IsExactMatch,
    bool ShowInBottomBar,
    bool IsSecondaryDiagnostic = false);

/// <summary>
/// Central route catalog matching Specification Section 2 plus the diagnostic /prototype screen.
/// </summary>
public static class NavigationCatalog
{
    public static IReadOnlyList<NavigationItem> All { get; } =
    [
        new("/", "", "Сегодня", "Сегодня", "home", true, true),
        new("/practice", "practice", "Практика", "Практика", "guitar", false, true),
        new("/chords", "chords", "Аккорды", "Аккорды", "chords", false, false),
        new("/theory", "theory", "Ноты и теория", "Ноты", "theory", false, false),
        new("/transitions", "transitions", "Переходы", "Переходы", "transitions", false, false),
        new("/songs", "songs", "Мои песни", "Песни", "songs", false, true),
        new("/exercises", "exercises", "Упражнения", "Упражнения", "exercises", false, false),
        new("/stats", "stats", "Прогресс", "Прогресс", "stats", false, true),
        new("/settings", "settings", "Настройки", "Настройки", "settings", false, false),
        new("/prototype", "prototype", "Диагностика", "Диагностика", "prototype", false, false, true)
    ];

    public static IReadOnlyList<NavigationItem> PrimarySections { get; } =
        All.Where(item => !item.IsSecondaryDiagnostic).ToArray();

    public static IReadOnlyList<NavigationItem> BottomBarItems { get; } =
        All.Where(item => item.ShowInBottomBar).ToArray();

    public static IReadOnlyList<NavigationItem> MoreSheetItems { get; } =
        All.Where(item => !item.ShowInBottomBar).ToArray();

    public static NavigationItem? FindByRelativePath(string relativePath)
    {
        var normalized = NormalizePath(relativePath);
        if (string.IsNullOrEmpty(normalized))
        {
            return All[0];
        }

        foreach (var item in All)
        {
            if (string.IsNullOrEmpty(item.Href))
            {
                continue;
            }

            if (normalized.Equals(item.Href, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(item.Href + "/", StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        return null;
    }

    public static bool IsMoreSectionActive(string relativePath)
    {
        var match = FindByRelativePath(relativePath);
        return match is not null && !match.ShowInBottomBar;
    }

    private static string NormalizePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return string.Empty;
        }

        var pathOnly = relativePath.Split('?', '#')[0].Trim('/');
        return pathOnly;
    }
}
