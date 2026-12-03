namespace VoidGuitar.Audio;

public enum MetronomeMode
{
    Standalone = 0,
    TablatureSynced = 1
}

/// <summary>
/// Enforces mutual exclusion between the native C# <see cref="MetronomeEngine"/>
/// and an external tablature player timeline (e.g. AlphaTab) so two unsynchronized
/// metronomes can never sound at the same time (SPECIFICATION.md 9.3 / 20.5).
/// </summary>
public sealed class MetronomeCoordinator
{
    private readonly Lock _sync = new();
    private bool _isTablaturePlaying;
    private bool _tablatureMetronomeEnabled;
    private bool _wasStandaloneActiveBeforeTablature;

    public MetronomeCoordinator(MetronomeEngine metronomeEngine)
    {
        ArgumentNullException.ThrowIfNull(metronomeEngine);
        Metronome = metronomeEngine;
    }

    public MetronomeEngine Metronome { get; }

    public MetronomeMode Mode
    {
        get
        {
            lock (_sync)
            {
                return _isTablaturePlaying ? MetronomeMode.TablatureSynced : MetronomeMode.Standalone;
            }
        }
    }

    public bool IsTablaturePlaying
    {
        get
        {
            lock (_sync)
            {
                return _isTablaturePlaying;
            }
        }
    }

    public bool TablatureMetronomeEnabled
    {
        get
        {
            lock (_sync)
            {
                return _tablatureMetronomeEnabled;
            }
        }
    }

    /// <summary>
    /// True only when standalone native metronome audio is actively permitted and playing.
    /// </summary>
    public bool IsStandaloneAudioActive
    {
        get
        {
            lock (_sync)
            {
                return !_isTablaturePlaying && Metronome.IsPlaying;
            }
        }
    }

    /// <summary>
    /// True only when tablature timeline playback is active AND its built-in metronome is enabled.
    /// Can never be true simultaneously with <see cref="IsStandaloneAudioActive"/>.
    /// </summary>
    public bool IsTablatureMetronomeAudioActive
    {
        get
        {
            lock (_sync)
            {
                return _isTablaturePlaying && _tablatureMetronomeEnabled;
            }
        }
    }

    public event Action<MetronomeMode>? ModeChanged;
    public event Action<bool>? TablatureMetronomeToggled;

    /// <summary>
    /// Attempts to start the standalone native C# <see cref="MetronomeEngine"/>.
    /// Blocked while tablature playback is active unless <paramref name="stopTablatureIfPlaying"/> is handled externally.
    /// </summary>
    /// <returns>True if standalone metronome started; false if suppressed by active tablature playback.</returns>
    public bool TryStartStandalone(long anchorSamplePosition = -1)
    {
        lock (_sync)
        {
            if (_isTablaturePlaying)
            {
                // Enforce mutual exclusion: never allow standalone clicks during active tablature playback.
                Metronome.Stop();
                return false;
            }

            Metronome.Start(anchorSamplePosition);
            return true;
        }
    }

    public void StopStandalone()
    {
        lock (_sync)
        {
            _wasStandaloneActiveBeforeTablature = false;
            Metronome.Stop();
        }
    }

    /// <summary>
    /// Notifies coordinator that tablature playback started.
    /// Immediately stops/mutes standalone <see cref="MetronomeEngine"/> and switches to <see cref="MetronomeMode.TablatureSynced"/>.
    /// </summary>
    public void NotifyTablaturePlaybackStarted(bool enableTablatureMetronome = false)
    {
        bool modeChanged = false;
        bool tabToggleChanged = false;

        lock (_sync)
        {
            if (!_isTablaturePlaying)
            {
                _wasStandaloneActiveBeforeTablature = Metronome.IsPlaying;
                Metronome.Stop();
                _isTablaturePlaying = true;
                modeChanged = true;
            }
            else if (Metronome.IsPlaying)
            {
                Metronome.Stop();
            }

            if (_tablatureMetronomeEnabled != enableTablatureMetronome)
            {
                _tablatureMetronomeEnabled = enableTablatureMetronome;
                tabToggleChanged = true;
            }
        }

        if (modeChanged)
        {
            ModeChanged?.Invoke(MetronomeMode.TablatureSynced);
        }

        if (tabToggleChanged)
        {
            TablatureMetronomeToggled?.Invoke(enableTablatureMetronome);
        }
    }

    public void SetTablatureMetronomeEnabled(bool enabled)
    {
        bool changed = false;
        lock (_sync)
        {
            if (_tablatureMetronomeEnabled != enabled)
            {
                _tablatureMetronomeEnabled = enabled;
                changed = true;
            }
        }

        if (changed)
        {
            TablatureMetronomeToggled?.Invoke(enabled);
        }
    }

    /// <summary>
    /// Notifies coordinator that tablature playback paused or stopped, returning to <see cref="MetronomeMode.Standalone"/>.
    /// </summary>
    public void NotifyTablaturePlaybackStopped(bool resumeStandaloneIfPreviouslyActive = false)
    {
        bool modeChanged = false;
        bool tabDisabled = false;

        lock (_sync)
        {
            if (_isTablaturePlaying)
            {
                _isTablaturePlaying = false;
                modeChanged = true;
            }

            if (_tablatureMetronomeEnabled)
            {
                _tablatureMetronomeEnabled = false;
                tabDisabled = true;
            }

            if (resumeStandaloneIfPreviouslyActive && _wasStandaloneActiveBeforeTablature)
            {
                Metronome.Start();
            }

            _wasStandaloneActiveBeforeTablature = false;
        }

        if (tabDisabled)
        {
            TablatureMetronomeToggled?.Invoke(false);
        }

        if (modeChanged)
        {
            ModeChanged?.Invoke(MetronomeMode.Standalone);
        }
    }

    /// <summary>
    /// Synchronizes BPM and time signature from an active song/tablature into standalone <see cref="MetronomeEngine"/>.
    /// </summary>
    public void SyncTempoFromTablature(double bpm, MetronomeTimeSignature? timeSignature = null)
    {
        MetronomeOptions current = Metronome.Options;
        Metronome.Configure(current with
        {
            Bpm = bpm,
            TimeSignature = timeSignature ?? current.TimeSignature
        });
    }
}
