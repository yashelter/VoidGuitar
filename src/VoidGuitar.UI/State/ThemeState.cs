namespace VoidGuitar.UI.State;

/// <summary>
/// Lightweight persisted UI state controlling Dark / Light / System CSS variable theming.
/// </summary>
public sealed class ThemeState
{
    public const string StorageKey = "voidguitar.theme";

    private bool _hasExplicitChange;

    public ThemeMode Mode { get; private set; } = ThemeMode.System;

    public bool SystemPrefersDark { get; private set; }

    public bool IsDarkEffective => Mode switch
    {
        ThemeMode.Dark => true,
        ThemeMode.Light => false,
        _ => SystemPrefersDark
    };

    public string DataThemeAttribute => Mode switch
    {
        ThemeMode.Dark => "dark",
        ThemeMode.Light => "light",
        _ => "system"
    };

    public string DisplayName => Mode switch
    {
        ThemeMode.Dark => "Тёмная",
        ThemeMode.Light => "Светлая",
        _ => SystemPrefersDark ? "Системная (тёмная)" : "Системная (светлая)"
    };

    public string ShortLabel => Mode switch
    {
        ThemeMode.Dark => "Тёмная",
        ThemeMode.Light => "Светлая",
        _ => "Система"
    };

    public event Action? Changed;

    public void SetTheme(ThemeMode mode)
    {
        _hasExplicitChange = true;
        if (Mode == mode)
        {
            return;
        }

        Mode = mode;
        Changed?.Invoke();
    }

    public void CycleTheme()
    {
        var next = Mode switch
        {
            ThemeMode.System => ThemeMode.Dark,
            ThemeMode.Dark => ThemeMode.Light,
            _ => ThemeMode.System
        };
        SetTheme(next);
    }

    public void InitializeFromHost(ThemeMode? savedMode, bool systemPrefersDark)
    {
        var changed = false;

        if (!_hasExplicitChange && savedMode.HasValue && Mode != savedMode.Value)
        {
            Mode = savedMode.Value;
            changed = true;
        }

        if (SystemPrefersDark != systemPrefersDark)
        {
            SystemPrefersDark = systemPrefersDark;
            changed = true;
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    public void UpdateSystemPreference(bool prefersDark)
    {
        if (SystemPrefersDark == prefersDark)
        {
            return;
        }

        SystemPrefersDark = prefersDark;
        Changed?.Invoke();
    }

    public static string ToStorageValue(ThemeMode mode) => mode switch
    {
        ThemeMode.Dark => "dark",
        ThemeMode.Light => "light",
        _ => "system"
    };

    public static bool TryParseMode(string? value, out ThemeMode mode)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "dark":
                mode = ThemeMode.Dark;
                return true;
            case "light":
                mode = ThemeMode.Light;
                return true;
            case "system":
                mode = ThemeMode.System;
                return true;
            default:
                mode = ThemeMode.System;
                return false;
        }
    }
}
