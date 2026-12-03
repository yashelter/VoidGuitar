namespace VoidGuitar.UI.State;

/// <summary>
/// Active global shell overlay hosted inside MainLayout without unmounting the current page.
/// </summary>
public enum ShellOverlayKind
{
    None = 0,
    Metronome = 1,
    Tuner = 2,
    MoreMenu = 3
}

/// <summary>
/// Shared UI shell state for global Metronome, Tuner, and Mobile "Ещё" overlays.
/// </summary>
public sealed class ShellOverlayState
{
    public const int MinBpm = 20;
    public const int MaxBpm = 260;

    public ShellOverlayKind ActiveOverlay { get; private set; } = ShellOverlayKind.None;

    public bool IsMetronomeOpen => ActiveOverlay == ShellOverlayKind.Metronome;
    public bool IsTunerOpen => ActiveOverlay == ShellOverlayKind.Tuner;
    public bool IsMoreMenuOpen => ActiveOverlay == ShellOverlayKind.MoreMenu;

    // Lightweight UI shell state preserved across routes and drawer open/close cycles.
    public int MetronomeBpm { get; private set; } = 80;
    public string MetronomeTimeSignature { get; private set; } = "4/4";
    public int MetronomeBeatsPerBar => MetronomeTimeSignature switch
    {
        "2/4" => 2,
        "3/4" => 3,
        "6/8" => 6,
        _ => 4
    };
    public string MetronomeSubdivision { get; private set; } = "Четверти";
    public bool MetronomeIsActive { get; private set; }
    public int MetronomeCurrentBeat { get; private set; } = 1;

    public bool TunerChromaticMode { get; private set; } = false;
    public string TunerTuningName { get; private set; } = "Стандарт (E–A–D–G–B–E)";
    public string TunerSelectedString { get; private set; } = "6E";

    public event Action? Changed;

    public void OpenMetronome() => SetOverlay(ShellOverlayKind.Metronome);

    public void ToggleMetronome() =>
        SetOverlay(IsMetronomeOpen ? ShellOverlayKind.None : ShellOverlayKind.Metronome);

    public void OpenTuner() => SetOverlay(ShellOverlayKind.Tuner);

    public void ToggleTuner() =>
        SetOverlay(IsTunerOpen ? ShellOverlayKind.None : ShellOverlayKind.Tuner);

    public void OpenMoreMenu() => SetOverlay(ShellOverlayKind.MoreMenu);

    public void ToggleMoreMenu() =>
        SetOverlay(IsMoreMenuOpen ? ShellOverlayKind.None : ShellOverlayKind.MoreMenu);

    public void CloseAll() => SetOverlay(ShellOverlayKind.None);

    public void CloseMoreMenu()
    {
        if (IsMoreMenuOpen)
        {
            SetOverlay(ShellOverlayKind.None);
        }
    }

    public void SetMetronomeBpm(int bpm)
    {
        var clamped = Math.Clamp(bpm, MinBpm, MaxBpm);
        if (MetronomeBpm == clamped)
        {
            return;
        }

        MetronomeBpm = clamped;
        Changed?.Invoke();
    }

    public void AdjustMetronomeBpm(int delta) => SetMetronomeBpm(MetronomeBpm + delta);

    public void SetMetronomeTimeSignature(string timeSignature)
    {
        if (string.IsNullOrWhiteSpace(timeSignature) || MetronomeTimeSignature == timeSignature)
        {
            return;
        }

        MetronomeTimeSignature = timeSignature;
        if (MetronomeCurrentBeat > MetronomeBeatsPerBar)
        {
            MetronomeCurrentBeat = 1;
        }

        Changed?.Invoke();
    }

    public void SetMetronomeSubdivision(string subdivision)
    {
        if (string.IsNullOrWhiteSpace(subdivision) || MetronomeSubdivision == subdivision)
        {
            return;
        }

        MetronomeSubdivision = subdivision;
        Changed?.Invoke();
    }

    public void ToggleMetronomePlayback()
    {
        MetronomeIsActive = !MetronomeIsActive;
        if (!MetronomeIsActive)
        {
            MetronomeCurrentBeat = 1;
        }

        Changed?.Invoke();
    }

    public void AdvancePreviewBeat()
    {
        MetronomeCurrentBeat = MetronomeCurrentBeat >= MetronomeBeatsPerBar ? 1 : MetronomeCurrentBeat + 1;
        Changed?.Invoke();
    }

    public void SyncMetronomeState(int bpm, string timeSignature, bool isActive, int currentBeat)
    {
        var clampedBpm = Math.Clamp(bpm, MinBpm, MaxBpm);
        var normalizedBeat = Math.Max(1, currentBeat);
        if (MetronomeBpm == clampedBpm
            && MetronomeTimeSignature == timeSignature
            && MetronomeIsActive == isActive
            && MetronomeCurrentBeat == normalizedBeat)
        {
            return;
        }

        MetronomeBpm = clampedBpm;
        if (!string.IsNullOrWhiteSpace(timeSignature))
        {
            MetronomeTimeSignature = timeSignature;
        }

        MetronomeIsActive = isActive;
        MetronomeCurrentBeat = normalizedBeat;
        Changed?.Invoke();
    }

    public void SetTunerMode(bool chromatic)
    {
        if (TunerChromaticMode == chromatic)
        {
            return;
        }

        TunerChromaticMode = chromatic;
        Changed?.Invoke();
    }

    public void SetTunerTuning(string tuningName)
    {
        if (string.IsNullOrWhiteSpace(tuningName) || TunerTuningName == tuningName)
        {
            return;
        }

        TunerTuningName = tuningName;
        Changed?.Invoke();
    }

    public void SelectTunerString(string stringLabel)
    {
        if (string.IsNullOrWhiteSpace(stringLabel))
        {
            return;
        }

        TunerSelectedString = stringLabel;
        TunerChromaticMode = false;
        Changed?.Invoke();
    }

    private void SetOverlay(ShellOverlayKind kind)
    {
        if (ActiveOverlay == kind)
        {
            return;
        }

        ActiveOverlay = kind;
        Changed?.Invoke();
    }
}
