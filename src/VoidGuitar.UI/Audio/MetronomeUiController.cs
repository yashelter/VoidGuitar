using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.UI.State;

namespace VoidGuitar.UI.Audio;

/// <summary>
/// UI-layer coordinator bridging <see cref="MetronomeEngine"/>, <see cref="TapTempoCalculator"/>,
/// <see cref="ChordPreviewSynthesizer"/>, <see cref="MetronomeBlankingWindow"/>, and optional native <see cref="IAudioOutputService"/>.
/// </summary>
public sealed class MetronomeUiController : IDisposable
{
    private readonly IAudioOutputService? _outputService;
    private readonly ShellOverlayState? _overlayState;

    public MetronomeUiController(IServiceProvider services, ShellOverlayState? overlayState = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _outputService = services.GetService<IAudioOutputService>();
        _overlayState = overlayState ?? services.GetService<ShellOverlayState>();

        BlankingWindow = new MetronomeBlankingWindow(halfWindowMs: 25.0, clock: TimeProvider.System);
        Engine = new MetronomeEngine(new MetronomeOptions { Bpm = 80.0 }, BlankingWindow);
        Coordinator = new MetronomeCoordinator(Engine);
        TapTempo = new TapTempoCalculator();
        PreviewSynthesizer = new ChordPreviewSynthesizer();
        OutputMixer = new CompositeAudioOutputSource();
        OutputMixer.AddSource(Engine);
        OutputMixer.AddSource(PreviewSynthesizer);

        Engine.BeatTriggered += HandleBeatTriggered;
        SyncOverlay();
    }

    public MetronomeBlankingWindow BlankingWindow { get; }
    public MetronomeCoordinator Coordinator { get; }
    public MetronomeEngine Engine { get; }
    public TapTempoCalculator TapTempo { get; }
    public ChordPreviewSynthesizer PreviewSynthesizer { get; }
    public CompositeAudioOutputSource OutputMixer { get; }

    public bool HasAudioOutput => _outputService is not null;
    public bool IsPlaying => Engine.IsPlaying;
    public double EffectiveBpm => Engine.CurrentBpm;
    public MetronomeOptions Options => Engine.Options;

    public int CurrentBeatInBar { get; private set; } = 1;
    public int CurrentBarNumber { get; private set; } = 1;
    public int CurrentSubdivisionIndex { get; private set; }
    public bool LastBeatIsAccent { get; private set; }
    public bool LastBeatIsCountIn { get; private set; }
    public bool LastBeatIsMuted { get; private set; }
    public long BeatPulseCounter { get; private set; }
    public string? LastError { get; private set; }

    public event Action? StateChanged;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        LastError = null;
        try
        {
            long anchorSample = -1;
            if (_outputService is not null)
            {
                _outputService.SetOutputSource(OutputMixer);
                if (!_outputService.IsRunning)
                {
                    await _outputService.StartAsync(cancellationToken: cancellationToken);
                }

                anchorSample = _outputService.SamplePosition;
            }

            CurrentBeatInBar = 1;
            CurrentBarNumber = Engine.Options.CountInBars > 0 ? -Engine.Options.CountInBars : 1;
            if (!Coordinator.TryStartStandalone(anchorSample))
            {
                LastError = "Сначала остановите воспроизведение табулатуры.";
            }
            SyncOverlay();
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            StateChanged?.Invoke();
        }
    }

    public void Stop()
    {
        Coordinator.StopStandalone();
        CurrentBeatInBar = 1;
        CurrentSubdivisionIndex = 0;
        LastBeatIsCountIn = false;
        LastBeatIsMuted = false;
        SyncOverlay();
        StateChanged?.Invoke();
    }

    public Task TogglePlaybackAsync(CancellationToken cancellationToken = default)
    {
        if (Engine.IsPlaying)
        {
            Stop();
            return Task.CompletedTask;
        }

        return StartAsync(cancellationToken);
    }

    /// <summary>
    /// Enforces Specification 9.3: pauses standalone C# metronome when AlphaTab timeline playback starts.
    /// </summary>
    public void NotifyExternalPlayerStateChanged(bool externalPlayerPlaying)
    {
        if (externalPlayerPlaying && Engine.IsPlaying)
        {
            Stop();
        }
    }

    public void SetBpm(double bpm)
    {
        Engine.SetBpm(bpm);
        if (Engine.Options.SpeedTrainer.Enabled)
        {
            var clamped = Math.Clamp(bpm, MetronomeEngine.MinBpm, MetronomeEngine.MaxBpm);
            Engine.Configure(Engine.Options with
            {
                Bpm = clamped,
                SpeedTrainer = Engine.Options.SpeedTrainer with { StartBpm = clamped }
            });
        }

        SyncOverlay();
        StateChanged?.Invoke();
    }

    public void AdjustBpm(double delta) => SetBpm(Engine.Options.Bpm + delta);

    public double? RegisterTapTempo()
    {
        var tapped = TapTempo.RecordTap();
        if (tapped.HasValue)
        {
            SetBpm(Math.Round(tapped.Value));
        }
        else
        {
            StateChanged?.Invoke();
        }

        return tapped;
    }

    public void UpdateOptions(Func<MetronomeOptions, MetronomeOptions> updater)
    {
        ArgumentNullException.ThrowIfNull(updater);
        var updated = updater(Engine.Options);
        Engine.Configure(updated);
        if (CurrentBeatInBar > updated.TimeSignature.BeatsPerBar)
        {
            CurrentBeatInBar = 1;
        }

        SyncOverlay();
        StateChanged?.Invoke();
    }

    public async Task PreviewChordAsync(string chordName, CancellationToken cancellationToken = default)
    {
        if (_outputService is null)
        {
            return;
        }

        _outputService.SetOutputSource(OutputMixer);
        if (!_outputService.IsRunning)
        {
            await _outputService.StartAsync(cancellationToken: cancellationToken);
        }

        PreviewSynthesizer.TriggerChord(chordName, _outputService.SampleRate, _outputService.SamplePosition);
    }

    public async Task PreviewNoteAsync(double frequencyHz, CancellationToken cancellationToken = default)
    {
        if (_outputService is null)
        {
            return;
        }

        _outputService.SetOutputSource(OutputMixer);
        if (!_outputService.IsRunning)
        {
            await _outputService.StartAsync(cancellationToken: cancellationToken);
        }

        PreviewSynthesizer.TriggerNote(frequencyHz, _outputService.SampleRate, _outputService.SamplePosition);
    }

    private long _lastBeatTimestamp;

    public double GetBeatOffsetMs(long timestamp, double beatMs)
    {
        long lastBeat = Interlocked.Read(ref _lastBeatTimestamp);
        return IsPlaying && lastBeat != 0
            ? Math.IEEERemainder(System.Diagnostics.Stopwatch.GetElapsedTime(lastBeat, timestamp).TotalMilliseconds, beatMs)
            : 0;
    }

    private void HandleBeatTriggered(MetronomeBeatEvent evt)
    {
        if (evt.SubdivisionIndex == 0)
        {
            Interlocked.Exchange(ref _lastBeatTimestamp, System.Diagnostics.Stopwatch.GetTimestamp());
        }

        CurrentBeatInBar = evt.BeatInBar;
        CurrentBarNumber = evt.BarNumber;
        CurrentSubdivisionIndex = evt.SubdivisionIndex;
        LastBeatIsAccent = evt.IsAccent;
        LastBeatIsCountIn = evt.IsCountIn;
        LastBeatIsMuted = evt.IsMuted;
        BeatPulseCounter++;
        SyncOverlay();
        StateChanged?.Invoke();
    }

    private void SyncOverlay()
    {
        _overlayState?.SyncMetronomeState(
            (int)Math.Round(Engine.CurrentBpm),
            Engine.Options.TimeSignature.ToString(),
            Engine.IsPlaying,
            CurrentBeatInBar);
    }

    public void Dispose()
    {
        Engine.BeatTriggered -= HandleBeatTriggered;
        Coordinator.StopStandalone();
    }
}
