using System.Collections.Frozen;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Storage;
using VoidGuitar.Storage.Repositories;
using VoidGuitar.UI.State;

namespace VoidGuitar.UI.Audio;

public enum TunerMicSensitivity
{
    High = 0,
    Standard = 1,
    NoisyRoom = 2
}

public sealed record TunerTuningPreset(
    string Key,
    string Label,
    string ShortLabel,
    GuitarTunerTuning Tuning,
    bool IsCustom = false,
    string Category = "Стандартные и пониженные");

public sealed record TunerStringSlot(
    int StringNumber,
    string Label,
    string NoteName,
    double FrequencyHz);

public sealed record TunerDisplaySnapshot(
    bool HasSignal,
    bool IsChromaticMode,
    int? LockedStringNumber,
    string DisplayNoteName,
    string TargetNoteName,
    int TargetStringNumber,
    double TargetFrequencyHz,
    float DetectedFrequencyHz,
    float CentsOffset,
    bool IsInTune,
    TunerDirection Direction,
    float Confidence,
    string SourceSummary)
{
    public float SignalOpacity { get; init; } = 1f;
}

/// <summary>
/// UI-layer coordinator connecting global <see cref="Components.TunerModal"/> with
/// <see cref="GuitarTunerEngine"/>, <see cref="LiveAudioAnalysisSession"/>, reference tone playback,
/// and deterministic test tone simulation when hardware microphone input is absent or denied.
/// </summary>
public sealed class TunerUiController : IAsyncDisposable
{
    public const float InTuneToleranceCents = 3.0f;

    private const double SIGNAL_HOLD_MILLISECONDS = 600.0;
    private const double SIGNAL_FADE_MILLISECONDS = 1000.0;

    private static readonly TunerTuningPreset[] s_presets =
    [
        new("standard", "Стандарт (E A D G B E)", "Standard", GuitarTunerTuning.Standard, Category: "Стандартные и пониженные"),
        new("eb", "Eb Standard (−½ тона)", "Eb Standard", GuitarTunerTuning.HalfStepDown, Category: "Стандартные и пониженные"),
        new("d", "D Standard (D G C F A D)", "D Standard", GuitarTunerTuning.DStandard, Category: "Стандартные и пониженные"),
        new("csharp", "C# Standard", "C# Standard", GuitarTunerTuning.CSharpStandard, Category: "Стандартные и пониженные"),
        new("c", "C Standard (C F Bb Eb G C)", "C Standard", GuitarTunerTuning.CStandard, Category: "Стандартные и пониженные"),
        new("b-baritone", "B Baritone (B E A D F# B)", "B Baritone", GuitarTunerTuning.BBaritone, Category: "Стандартные и пониженные"),
        new("drop-d", "Drop D (D A D G B E)", "Drop D", GuitarTunerTuning.DropD, Category: "Drop-строи"),
        new("drop-csharp", "Drop C#", "Drop C#", GuitarTunerTuning.DropCSharp, Category: "Drop-строи"),
        new("drop-c", "Drop C (C G C F A D)", "Drop C", GuitarTunerTuning.DropC, Category: "Drop-строи"),
        new("drop-b", "Drop B (B F# B E G# C#)", "Drop B", GuitarTunerTuning.DropB, Category: "Drop-строи"),
        new("drop-a", "Drop A (A E A D F# B)", "Drop A", GuitarTunerTuning.DropA, Category: "Drop-строи"),
        new("dadgad", "DADGAD (D A D G A D)", "DADGAD", GuitarTunerTuning.Dadgad, Category: "Открытые и акустика"),
        new("open-g", "Open G (D G D G B D)", "Open G", GuitarTunerTuning.OpenG, Category: "Открытые и акустика"),
        new("open-d", "Open D (D A D F# A D)", "Open D", GuitarTunerTuning.OpenD, Category: "Открытые и акустика"),
        new("open-e", "Open E (E B E G# B E)", "Open E", GuitarTunerTuning.OpenE, Category: "Открытые и акустика"),
        new("open-c", "Open C (C G C G C E)", "Open C", GuitarTunerTuning.OpenC, Category: "Открытые и акустика"),
        new("double-drop-d", "Double Drop D", "Double Drop D", GuitarTunerTuning.DoubleDropD, Category: "Открытые и акустика")
    ];

    private readonly UiDataAccessService _dataAccess;
    private readonly IAudioInputService? _inputService;
    private readonly IAudioOutputService? _outputService;
    private readonly MetronomeUiController? _metronomeController;
    private readonly ShellOverlayState? _overlayState;
    private readonly ISettingsRepository? _settingsRepository;
    private readonly GuitarTunerEngine _tunerEngine;
    private readonly TimeProvider _timeProvider;
    private readonly ChordPreviewSynthesizer _fallbackSynth = new();
    private readonly GuitarSignalSynthesizer _signalSynthesizer = new();
    private readonly YinPitchDetector _fallbackPitchDetector = new();
    private readonly List<TunerTuningPreset> _presets = [.. s_presets];
    private readonly Lock _stateLock = new();
    private readonly HashSet<int> _tunedStrings = [];
    private FrozenSet<int> _tunedStringsSnapshot = FrozenSet<int>.Empty;
    private readonly TunerPitchSmoother _pitchSmoother = new();
    private readonly TunerPitchHistoryBuffer _historyBuffer = new(128);
    private int _lastHistoryString = -1;
    private long _suppressAutoConfirmUntilTimestamp;
    private long _chimeBleedGuardUntilTimestamp;
    private int _suppressedReferenceString;
    private bool _subscribedToInputStatus;

    private LiveAudioAnalysisSession? _liveSession;
    private LivePitchReading _lastPitchReading;
    private bool _subscribedToSession;
    private long _lastUiNotifyTimestamp;
    private long? _lastSignalTimestamp;
    private bool _isChromaticMode;
    private int? _stableAutoStringNumber;
    private int? _pendingAutoStringNumber;
    private int _pendingAutoStringCount;
    private int? _inTuneStreakString;
    private int _inTuneStreakCount;
    private float _prevFrameRmsDb = -100f;
    private float _pluckPeakRmsDb = -100f;
    private long? _pluckOnsetTimestamp;
    private bool _pluckStringLocked;
    private float _trackedFrequencyHz;
    private float _outlierCandidateHz;
    private int _outlierStreakCount;

    public TunerUiController(IServiceProvider services, ShellOverlayState? overlayState = null, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _dataAccess = services.GetService<UiDataAccessService>() ?? new UiDataAccessService(services);
        _inputService = services.GetService<AudioInputCoordinator>()?.CreateChannel(tuner: true) ?? services.GetService<IAudioInputService>();
        _outputService = services.GetService<IAudioOutputService>();
        _metronomeController = services.GetService<MetronomeUiController>();
        _overlayState = overlayState ?? services.GetService<ShellOverlayState>();
        _settingsRepository = services.GetService<ISettingsRepository>();

        _tunerEngine = new GuitarTunerEngine(GuitarTunerTuning.Standard, InTuneToleranceCents);
        CurrentSnapshot = BuildIdleSnapshot("Ожидание сигнала");
    }

    public IReadOnlyList<TunerTuningPreset> Presets => _presets;
    public TunerTuningPreset ActivePreset => _presets.FirstOrDefault(p => string.Equals(p.Key, SelectedTuningKey, StringComparison.OrdinalIgnoreCase)) ?? _presets[0];
    public string SelectedTuningKey { get; private set; } = "standard";
    public bool IsChromaticMode => _isChromaticMode;
    public int? LockedStringNumber => _tunerEngine.LockedStringNumber;
    public IReadOnlySet<int> TunedStrings => Volatile.Read(ref _tunedStringsSnapshot);
    private const int REQUIRED_STABLE_READINGS = 2;
    public int TuningProgress => Math.Min(100, _inTuneStreakCount * 100 / REQUIRED_STABLE_READINGS);
    public bool AllStringsTuned => Volatile.Read(ref _tunedStringsSnapshot).Count == 6;
    public bool EnableConfirmationChime { get; set; } = true;
    public double ReferencePitchHz => _tunerEngine.ReferencePitchHz;
    public float ToleranceCents => _tunerEngine.InTuneToleranceCents;
    public float NoiseGateDb { get; private set; } = -58f;
    public TunerMicSensitivity MicSensitivity { get; private set; } = TunerMicSensitivity.Standard;

    public void SetNoiseGateDb(float gateDb)
    {
        NoiseGateDb = Math.Clamp(gateDb, -76f, -28f);
        MicSensitivity = NoiseGateDb <= -64f
            ? TunerMicSensitivity.High
            : NoiseGateDb <= -50f ? TunerMicSensitivity.Standard : TunerMicSensitivity.NoisyRoom;
        ApplyTunerSensitivityProfile();
        StateChanged?.Invoke();
    }

    public void SetMicSensitivity(TunerMicSensitivity sensitivity)
    {
        MicSensitivity = sensitivity;
        NoiseGateDb = sensitivity switch
        {
            TunerMicSensitivity.High => -68f,
            TunerMicSensitivity.Standard => -58f,
            TunerMicSensitivity.NoisyRoom => -44f,
            _ => -58f
        };
        ApplyTunerSensitivityProfile();
        StateChanged?.Invoke();
    }

    private void ApplyTunerSensitivityProfile()
    {
        // Keep confidence threshold high enough (>= 0.68) so ambient fan/AC hum is rejected,
        // while letting the user slide the noise gate freely from -76 dB (quiet unplugged electric) to -28 dB (loud room).
        float minConfidence = NoiseGateDb <= -65f ? 0.62f : 0.68f;
        const double marginDb = 4.0;
        double floorDb = NoiseGateDb - marginDb;

        _tunerEngine.MinimumPitchConfidence = minConfidence;
        _liveSession?.ApplyCalibration(
            noiseFloorDb: floorDb,
            gateMarginDb: marginDb,
            onsetSensitivity: 0.5,
            confidenceThreshold: minConfidence,
            useMetronomeBlanking: false,
            measuredLatencyMs: 0);
    }

    public float[] GetHistorySnapshot()
    {
        lock (_stateLock)
        {
            float[] copy = new float[_historyBuffer.Count];
            _historyBuffer.CopyNewestFirst(copy);
            return copy;
        }
    }

    public void SetReferencePitch(double hz)
    {
        _tunerEngine.ReferencePitchHz = Math.Clamp(hz, 415.0, 466.0);
        if (_lastPitchReading.HasPitch)
        {
            RecomputeFromPitch(_lastPitchReading, CurrentSnapshot.SourceSummary);
        }
        else
        {
            CurrentSnapshot = BuildIdleSnapshot(CurrentSnapshot.SourceSummary);
        }

        StateChanged?.Invoke();
    }

    public void SetToleranceCents(float cents)
    {
        _tunerEngine.InTuneToleranceCents = Math.Clamp(cents, 1.0f, 10.0f);
        StateChanged?.Invoke();
    }

    public bool HasMicrophoneInput => _inputService is not null;
    public bool HasAudioOutput => _outputService is not null;
    public bool IsListening { get; private set; }
    public bool IsPermissionDeniedOrError { get; private set; }
    public string? LastError { get; private set; }

    public SignalLevelMetrics LatestLevel { get; private set; } = SignalLevelMetrics.Silence;
    public TunerDisplaySnapshot CurrentSnapshot { get; private set; }

    public event Action? StateChanged;

    public IReadOnlyList<TunerStringSlot> GetStringSlots()
    {
        var slots = new TunerStringSlot[6];
        for (var i = 0; i < 6; i++)
        {
            var stringNumber = GuitarTunerTuning.IndexToStringNumber(i);
            var baseHz = _tunerEngine.Tuning.StringFrequenciesHzLowToHigh[i];
            var hz = _tunerEngine.ScaleFrequency(baseHz);
            var (_, noteName, _, _) = GuitarNoteFrequencies.FrequencyToPitchInfo(baseHz);
            var pitchClass = noteName.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            if (stringNumber == 1 && pitchClass == "E")
            {
                pitchClass = "e";
            }

            slots[i] = new TunerStringSlot(stringNumber, $"{stringNumber}{pitchClass}", noteName, hz);
        }

        // Return 6..1 order for intuitive bass-to-treble layout
        return slots;
    }

    public async Task StartListeningAsync(CancellationToken cancellationToken = default)
    {
        LastError = null;
        IsPermissionDeniedOrError = false;

        if (_inputService is null)
        {
            IsListening = false;
            CurrentSnapshot = BuildIdleSnapshot("Микрофон недоступен в текущем хосте — используйте тест или эталонный тон");
            StateChanged?.Invoke();
            return;
        }

        try
        {
            DeviceSettings deviceSettings = await LoadDeviceSettingsAsync(cancellationToken);
            if (deviceSettings.InputMode == AudioSourceMode.ManualOnly)
            {
                IsListening = false;
                CurrentSnapshot = BuildIdleSnapshot("Режим без микрофона — используйте тест или эталонный тон");
                StateChanged?.Invoke();
                return;
            }

            if (!string.IsNullOrWhiteSpace(deviceSettings.PreferredInputDeviceId))
            {
                try
                {
                    await _inputService.SelectDeviceAsync(deviceSettings.PreferredInputDeviceId, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Keep default input device if preferred device is unavailable.
                }
            }

            if (_liveSession is null)
            {
                _liveSession = new LiveAudioAnalysisSession(
                    _inputService,
                    blankingWindow: _metronomeController?.BlankingWindow);
            }

            if (!_subscribedToSession)
            {
                _liveSession.PitchDetected += HandlePitchDetected;
                _liveSession.LevelUpdated += HandleLevelUpdated;
                _subscribedToSession = true;
            }

            _liveSession.ApplyCalibration(
                deviceSettings.NoiseFloorDb,
                deviceSettings.NoiseGateMarginDb,
                deviceSettings.OnsetSensitivity,
                deviceSettings.ConfidenceThreshold,
                useMetronomeBlanking: !deviceSettings.UseHeadphoneMode, measuredLatencyMs: deviceSettings.MeasuredLatencyMs);
            ApplyTunerSensitivityProfile();

            _liveSession.Mode = AudioAnalysisMode.TunerOnly;
            _liveSession.Reset();
            _lastPitchReading = default;
            _lastSignalTimestamp = null;
            ResetAutoHysteresis();

            if (!_subscribedToInputStatus)
            {
                _inputService.StatusChanged += HandleInputStatusChanged;
                _subscribedToInputStatus = true;
            }

            await _liveSession.StartAsync(48000, cancellationToken);
            if (_inputService.Status == AudioInputStatus.PermissionDenied)
            {
                await DetachSessionSafelyAsync(cancellationToken);
                IsListening = false;
                IsPermissionDeniedOrError = true;
                LastError = "Нет доступа к микрофону. Разрешите микрофон в настройках устройства.";
                CurrentSnapshot = BuildIdleSnapshot(LastError);
            }
            else if (_inputService.Status is AudioInputStatus.DeviceDisconnected or AudioInputStatus.Faulted)
            {
                await DetachSessionSafelyAsync(cancellationToken);
                IsListening = false;
                IsPermissionDeniedOrError = true;
                LastError = "Микрофон или аудиоинтерфейс недоступен.";
                CurrentSnapshot = BuildIdleSnapshot(LastError);
            }
            else
            {
                IsListening = true;
                CurrentSnapshot = BuildIdleSnapshot("Слушаю микрофон...");
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            IsListening = false;
            IsPermissionDeniedOrError = true;
            LastError = $"Доступ к микрофону отклонён: {ex.Message}";
            CurrentSnapshot = BuildIdleSnapshot("Нет доступа к микрофону — используйте эталонный тон или симулятор");
        }
        catch (Exception ex)
        {
            IsListening = false;
            IsPermissionDeniedOrError = true;
            LastError = $"Не удалось запустить микрофон: {ex.Message}";
            CurrentSnapshot = BuildIdleSnapshot("Ошибка запуска микрофона — доступны тест и эталонный тон");
        }

        StateChanged?.Invoke();
    }

    private async Task DetachSessionSafelyAsync(CancellationToken cancellationToken)
    {
        if (_liveSession is null)
        {
            return;
        }

        if (_subscribedToSession)
        {
            _liveSession.PitchDetected -= HandlePitchDetected;
            _liveSession.LevelUpdated -= HandleLevelUpdated;
            _subscribedToSession = false;
        }

        try
        {
            await _liveSession.StopAsync(cancellationToken);
        }
        catch
        {
        }
    }

    private void HandleInputStatusChanged(AudioInputStatus status)
    {
        if (status == AudioInputStatus.PermissionDenied)
        {
            IsListening = false;
            IsPermissionDeniedOrError = true;
            LastError = "Нет доступа к микрофону. Разрешите микрофон в настройках устройства.";
            CurrentSnapshot = BuildIdleSnapshot(LastError);
            MaybeNotifyThrottled(force: true);
        }
        else if (status is AudioInputStatus.DeviceDisconnected or AudioInputStatus.Faulted && IsListening)
        {
            IsListening = false;
            IsPermissionDeniedOrError = true;
            LastError = status == AudioInputStatus.DeviceDisconnected
                ? "Аудиоустройство отключено."
                : "Ошибка захвата звука с микрофона.";
            CurrentSnapshot = BuildIdleSnapshot(LastError);
            MaybeNotifyThrottled(force: true);
        }
    }

    public async Task StopListeningAsync(CancellationToken cancellationToken = default)
    {
        if (_inputService is not null && _subscribedToInputStatus)
        {
            _inputService.StatusChanged -= HandleInputStatusChanged;
            _subscribedToInputStatus = false;
        }

        await DetachSessionSafelyAsync(cancellationToken);

        IsListening = false;
        LatestLevel = SignalLevelMetrics.Silence;
        _lastPitchReading = default;
        _lastSignalTimestamp = null;
        ResetAutoHysteresis();
        CurrentSnapshot = BuildIdleSnapshot(IsPermissionDeniedOrError ? (LastError ?? "Микрофон остановлен") : "Тюнер на паузе");
        StateChanged?.Invoke();
    }

    public void ResetTunedStrings()
    {
        ClearTunedStrings();
        _inTuneStreakString = null;
        _inTuneStreakCount = 0;
        StateChanged?.Invoke();
    }

    private void ClearTunedStrings()
    {
        lock (_stateLock)
        {
            _tunedStrings.Clear();
            Volatile.Write(ref _tunedStringsSnapshot, FrozenSet<int>.Empty);
        }
    }

    public void SetChromaticMode(bool chromatic)
    {
        _isChromaticMode = chromatic;
        if (chromatic)
        {
            _tunerEngine.LockedStringNumber = null;
        }

        ResetAutoHysteresis();
        _overlayState?.SetTunerMode(chromatic);

        if (_lastPitchReading.HasPitch)
        {
            RecomputeFromPitch(_lastPitchReading, "Пересчёт");
        }
        else
        {
            CurrentSnapshot = BuildIdleSnapshot(CurrentSnapshot.SourceSummary);
        }

        StateChanged?.Invoke();
    }

    public void SelectStringLock(int? stringNumber)
    {
        if (stringNumber is null)
        {
            _isChromaticMode = false;
            _tunerEngine.LockedStringNumber = null;
            _overlayState?.SetTunerMode(false);
        }
        else
        {
            _isChromaticMode = false;
            _tunerEngine.LockedStringNumber = Math.Clamp(stringNumber.Value, 1, 6);
            var slot = GetStringSlots().FirstOrDefault(s => s.StringNumber == _tunerEngine.LockedStringNumber);
            if (slot is not null)
            {
                _overlayState?.SelectTunerString(slot.Label);
            }
        }

        ResetAutoHysteresis();
        if (_lastPitchReading.HasPitch)
        {
            RecomputeFromPitch(_lastPitchReading, "Пересчёт по струне");
        }
        else
        {
            CurrentSnapshot = BuildIdleSnapshot(CurrentSnapshot.SourceSummary);
        }

        StateChanged?.Invoke();
    }

    public void SetTuningPreset(string key)
    {
        var preset = _presets.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) ?? _presets[0];
        SelectedTuningKey = preset.Key;
        _tunerEngine.Tuning = preset.Tuning;
        ClearTunedStrings();
        ResetAutoHysteresis();
        _overlayState?.SetTunerTuning(preset.Label);

        if (_lastPitchReading.HasPitch)
        {
            RecomputeFromPitch(_lastPitchReading, "Пересчёт строя");
        }
        else
        {
            CurrentSnapshot = BuildIdleSnapshot(CurrentSnapshot.SourceSummary);
        }

        StateChanged?.Invoke();
    }

    public async Task LoadCustomTuningsAsync(CancellationToken cancellationToken = default)
    {
        if (_settingsRepository is null)
        {
            return;
        }

        try
        {
            var customTunings = await _settingsRepository.GetCustomTuningsAsync(
                await _dataAccess.EnsureInitializedAsync(cancellationToken),
                cancellationToken);

            _presets.Clear();
            _presets.AddRange(s_presets);

            foreach (var tuning in customTunings)
            {
                if (tuning.OpenStringMidiNotes.Count != 6)
                {
                    continue;
                }

                var tunerTuning = GuitarTunerTuning.FromMidiNotes(
                    tuning.Name,
                    tuning.OpenStringMidiNotes.ToArray());
                var label = string.IsNullOrWhiteSpace(tuning.RussianName) ? tuning.Name : tuning.RussianName;
                _presets.Add(new TunerTuningPreset(tuning.Id, label, tuning.Name, tunerTuning, IsCustom: true, Category: "Мои строи"));
            }

            StateChanged?.Invoke();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Keep built-in presets if storage read fails.
        }
    }

    public async Task<bool> SaveCustomTuningAsync(
        string name,
        IReadOnlyList<int> openStringMidiNotesLowToHigh,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || openStringMidiNotesLowToHigh.Count != 6)
        {
            return false;
        }

        string trimmed = name.Trim();
        string id = $"custom-{Guid.NewGuid():N}"[..15];
        var tuning = new Tuning(id, trimmed, trimmed, openStringMidiNotesLowToHigh);

        if (_settingsRepository is not null)
        {
            await _settingsRepository.SaveCustomTuningAsync(
                await _dataAccess.EnsureInitializedAsync(cancellationToken),
                tuning,
                cancellationToken);
        }

        var tunerTuning = GuitarTunerTuning.FromMidiNotes(trimmed, openStringMidiNotesLowToHigh.ToArray());
        var preset = new TunerTuningPreset(id, trimmed, trimmed, tunerTuning, IsCustom: true, Category: "Мои строи");
        _presets.Add(preset);
        SetTuningPreset(id);
        return true;
    }

    private async Task<DeviceSettings> LoadDeviceSettingsAsync(CancellationToken cancellationToken)
    {
        if (_settingsRepository is null)
        {
            return new DeviceSettings();
        }

        try
        {
            return await _settingsRepository.GetDeviceSettingsAsync(
                await _dataAccess.EnsureInitializedAsync(cancellationToken),
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new DeviceSettings();
        }
    }

    public Task PlayReferenceToneAsync(int stringNumber, CancellationToken cancellationToken = default)
    {
        int clamped = Math.Clamp(stringNumber, 1, 6);
        long suppressTicks = (long)(2.0 * _timeProvider.TimestampFrequency);
        Volatile.Write(ref _suppressedReferenceString, clamped);
        Volatile.Write(ref _suppressAutoConfirmUntilTimestamp, _timeProvider.GetTimestamp() + suppressTicks);
        return PlayReferenceToneInternalAsync(clamped, durationSeconds: 1.8, cancellationToken);
    }

    private async Task PlayReferenceToneInternalAsync(int stringNumber, double durationSeconds, CancellationToken cancellationToken)
    {
        if (_outputService is null)
        {
            return;
        }

        var mixer = _metronomeController?.OutputMixer;
        if (mixer is not null)
        {
            _outputService.SetOutputSource(mixer);
        }
        else
        {
            _outputService.SetOutputSource(_fallbackSynth);
        }

        if (!_outputService.IsRunning)
        {
            await _outputService.StartAsync(cancellationToken: cancellationToken);
        }

        var synth = _metronomeController?.PreviewSynthesizer ?? _fallbackSynth;
        _tunerEngine.PlayReferenceTone(
            Math.Clamp(stringNumber, 1, 6),
            synth,
            _outputService.SampleRate > 0 ? _outputService.SampleRate : 48000,
            durationSeconds: durationSeconds);
    }

    private async Task PlayConfirmationChimeAsync(bool allStringsTuned)
    {
        try
        {
            if (_outputService is null)
            {
                return;
            }

            long guardTicks = (long)((allStringsTuned ? 0.95 : 0.75) * _timeProvider.TimestampFrequency);
            Volatile.Write(ref _chimeBleedGuardUntilTimestamp, _timeProvider.GetTimestamp() + guardTicks);

            var mixer = _metronomeController?.OutputMixer;
            if (mixer is not null)
            {
                _outputService.SetOutputSource(mixer);
            }
            else
            {
                _outputService.SetOutputSource(_fallbackSynth);
            }

            if (!_outputService.IsRunning)
            {
                await _outputService.StartAsync(cancellationToken: CancellationToken.None);
            }

            var synth = _metronomeController?.PreviewSynthesizer ?? _fallbackSynth;
            int sampleRate = _outputService.SampleRate > 0 ? _outputService.SampleRate : 48000;
            synth.TriggerConfirmationChime(completeChord: allStringsTuned, sampleRate: sampleRate);
        }
        catch
        {
            // Ignore audio output errors for optional confirmation chime.
        }
    }

    private bool IsLikelyChimeBleed(float frequencyHz)
    {
        if (_timeProvider.GetTimestamp() >= Volatile.Read(ref _chimeBleedGuardUntilTimestamp))
        {
            return false;
        }

        var stringFreqs = _tunerEngine.Tuning.StringFrequenciesHzLowToHigh;
        for (int i = 0; i < stringFreqs.Count; i++)
        {
            double targetHz = _tunerEngine.ScaleFrequency(stringFreqs[i]);
            if (Math.Abs(1200.0 * Math.Log2(frequencyHz / targetHz)) <= 80.0)
            {
                return false;
            }
        }

        return frequencyHz >= 415f;
    }

    public void RunSimulatedTestTone(int? stringNumber = null, float centsOffset = 0f)
    {
        var targetString = stringNumber ?? _tunerEngine.LockedStringNumber ?? 6;
        var slot = GetStringSlots().FirstOrDefault(s => s.StringNumber == targetString) ?? GetStringSlots()[0];
        var frequency = slot.FrequencyHz * Math.Pow(2.0, centsOffset / 1200.0);

        var samples = _signalSynthesizer.SynthesizeNote(
            frequency,
            durationSeconds: 8192.0 / 48000.0,
            amplitude: 0.72,
            new GuitarSynthOptions
            {
                SampleRate = 48000,
                NoiseLevel = 0.002f,
                Seed = 77
            });

        var level = new SignalLevelAnalyzer().Analyze(samples);
        LatestLevel = level;

        var pitch = _fallbackPitchDetector.Detect(samples, 48000);
        var reading = new LivePitchReading(
            pitch.HasPitch,
            pitch.FrequencyHz,
            pitch.MidiNote,
            pitch.NoteName,
            pitch.PitchClass,
            pitch.CentsOffset,
            pitch.Confidence,
            0.0,
            0);

        _lastPitchReading = reading;
        RecomputeFromPitch(
            reading,
            $"Тест-сигнал ({slot.NoteName} {(centsOffset >= 0 ? "+" : string.Empty)}{centsOffset:0} ¢)",
            isSimulated: true);
        StateChanged?.Invoke();
    }

    private void HandleLevelUpdated(SignalLevelMetrics level)
    {
        LatestLevel = level;
        MaybeNotifyThrottled();
    }

    private void HandlePitchDetected(LivePitchReading reading)
    {
        if (!reading.HasPitch || reading.FrequencyHz <= 0f || reading.Confidence < _tunerEngine.MinimumPitchConfidence)
        {
            _prevFrameRmsDb = LatestLevel.RmsDb;
            _inTuneStreakString = null;
            _inTuneStreakCount = 0;
            _pendingAutoStringNumber = null;
            _pendingAutoStringCount = 0;
            if (CurrentSnapshot.HasSignal && _lastSignalTimestamp is long lastSignalTimestamp)
            {
                double elapsedMilliseconds = _timeProvider.GetElapsedTime(lastSignalTimestamp).TotalMilliseconds;
                if (elapsedMilliseconds < SIGNAL_HOLD_MILLISECONDS + SIGNAL_FADE_MILLISECONDS)
                {
                    float opacity = (float)Math.Clamp(
                        1.0 - (elapsedMilliseconds - SIGNAL_HOLD_MILLISECONDS) / SIGNAL_FADE_MILLISECONDS,
                        0.0,
                        1.0);
                    CurrentSnapshot = CurrentSnapshot with { SignalOpacity = opacity };
                    MaybeNotifyThrottled();
                }
                else
                {
                    _lastPitchReading = default;
                    _lastSignalTimestamp = null;
                    ResetAutoHysteresis();
                    CurrentSnapshot = BuildIdleSnapshot("Ожидание звука...");
                    MaybeNotifyThrottled(force: true);
                }
            }

            return;
        }

        if (!_isChromaticMode && IsLikelyChimeBleed(reading.FrequencyHz))
        {
            return;
        }

        long nowTimestamp = _timeProvider.GetTimestamp();
        float currentRmsDb = LatestLevel.RmsDb;
        float rmsRiseDb = currentRmsDb - _prevFrameRmsDb;
        bool hadPrevSignal = _lastSignalTimestamp is not null;
        double gapMs = _lastSignalTimestamp is long prevTs
            ? _timeProvider.GetElapsedTime(prevTs, nowTimestamp).TotalMilliseconds
            : double.MaxValue;

        // Detect a fresh single-string pluck: either after >260 ms pause or a distinct >= +5.5 dB attack rise.
        bool isNewPluck = !hadPrevSignal || gapMs > 260.0 || (currentRmsDb > -64f && rmsRiseDb >= 5.5f);
        bool isSharpLoudAttack = currentRmsDb > -48f && rmsRiseDb >= 8.0f && hadPrevSignal && gapMs <= 260.0;
        _prevFrameRmsDb = currentRmsDb;

        if (isNewPluck)
        {
            _pluckOnsetTimestamp = nowTimestamp;
            _pluckPeakRmsDb = currentRmsDb;
            _pluckStringLocked = false;
            _outlierStreakCount = 0;
            _pendingAutoStringNumber = null;
            _pendingAutoStringCount = 0;
            if (gapMs > 120.0)
            {
                _trackedFrequencyHz = 0f;
                lock (_stateLock)
                {
                    _pitchSmoother.Reset();
                }
            }

            // Skip the initial chaotic pick snap / high-displacement tension swell on a sharp re-pluck.
            if (isSharpLoudAttack)
            {
                return;
            }
        }
        else if (_pluckOnsetTimestamp is long onsetTs)
        {
            double sincePluckMs = _timeProvider.GetElapsedTime(onsetTs, nowTimestamp).TotalMilliseconds;
            if (sincePluckMs <= 140.0 && currentRmsDb > _pluckPeakRmsDb)
            {
                _pluckPeakRmsDb = currentRmsDb;
            }

            // Skip initial 55 ms transient only when pluck jumped sharply above ambient/previous decay.
            if (sincePluckMs < 55.0 && _pluckPeakRmsDb > -45f && reading.Confidence < 0.86f)
            {
                return;
            }

            // Ignore noisy end-of-sustain tail once string has decayed >16 dB below pluck peak
            // or sits right near the noise gate with weak confidence.
            if (sincePluckMs > 180.0
                && reading.Confidence < 0.78f
                && ((_pluckPeakRmsDb > -56f && (_pluckPeakRmsDb - currentRmsDb) > 16.0f)
                    || currentRmsDb < NoiseGateDb + 2.5f))
            {
                return;
            }
        }

        // Fold 2nd / 3rd decay harmonics back to the tracked single-string fundamental before string selection.
        if (_trackedFrequencyHz > 0f)
        {
            for (int k = 2; k <= 3; k++)
            {
                float foldedHz = reading.FrequencyHz / k;
                double diffToTrackedCents = Math.Abs(1200.0 * Math.Log2(foldedHz / _trackedFrequencyHz));
                if (diffToTrackedCents <= 60.0)
                {
                    (int midi, string noteName, string pitchClass, float cents) =
                        GuitarNoteFrequencies.FrequencyToPitchInfo(foldedHz);
                    reading = reading with
                    {
                        FrequencyHz = foldedHz,
                        MidiNote = midi,
                        NoteName = noteName,
                        PitchClass = pitchClass,
                        CentsOffset = cents
                    };
                    break;
                }
            }
        }

        int? stabilizedAutoString = null;
        if (!_isChromaticMode && _tunerEngine.LockedStringNumber is null)
        {
            var pitchResult = new PitchDetectionResult(
                reading.HasPitch,
                reading.FrequencyHz,
                reading.MidiNote,
                reading.NoteName,
                reading.PitchClass,
                reading.CentsOffset,
                reading.Confidence);
            var rawDetectedString = _tunerEngine.ProcessPitch(pitchResult).TargetStringNumber;

            if (_stableAutoStringNumber is null)
            {
                if (reading.Confidence >= 0.82f)
                {
                    _stableAutoStringNumber = rawDetectedString;
                    _pluckStringLocked = true;
                    _trackedFrequencyHz = reading.FrequencyHz;
                    _pendingAutoStringNumber = null;
                    _pendingAutoStringCount = 0;
                }
                else
                {
                    if (_pendingAutoStringNumber == rawDetectedString)
                    {
                        _pendingAutoStringCount++;
                    }
                    else
                    {
                        _pendingAutoStringNumber = rawDetectedString;
                        _pendingAutoStringCount = 1;
                    }

                    if (_pendingAutoStringCount >= 2)
                    {
                        _stableAutoStringNumber = rawDetectedString;
                        _pluckStringLocked = true;
                        _trackedFrequencyHz = reading.FrequencyHz;
                        _pendingAutoStringNumber = null;
                        _pendingAutoStringCount = 0;
                    }
                    else
                    {
                        return;
                    }
                }
            }
            else if (rawDetectedString != _stableAutoStringNumber.Value)
            {
                bool chimeGuardActive = nowTimestamp < Volatile.Read(ref _chimeBleedGuardUntilTimestamp);
                if (chimeGuardActive && reading.Confidence < 0.78f)
                {
                    return;
                }

                // Single-string rule: while a plucked string is decaying (no new pluck onset), keep auto-detection
                // locked to that string so turning the peg or harmonic decay never jumps across strings.
                // Only switch without an RMS jump if 6+ ultra-clean non-harmonic frames confirm another string.
                bool isHarmonicOfTracked = false;
                if (_trackedFrequencyHz > 0f)
                {
                    double ratio = reading.FrequencyHz / _trackedFrequencyHz;
                    isHarmonicOfTracked = Math.Abs(ratio - 2.0) < 0.14
                        || Math.Abs(ratio - 3.0) < 0.20
                        || Math.Abs(ratio - 0.5) < 0.07;
                }

                if (isHarmonicOfTracked || (_pluckStringLocked && reading.Confidence < 0.88f))
                {
                    _pendingAutoStringNumber = null;
                    _pendingAutoStringCount = 0;
                    stabilizedAutoString = _stableAutoStringNumber;
                }
                else
                {
                    if (_pendingAutoStringNumber == rawDetectedString)
                    {
                        _pendingAutoStringCount++;
                    }
                    else
                    {
                        _pendingAutoStringNumber = rawDetectedString;
                        _pendingAutoStringCount = 1;
                    }

                    int requiredFrames = !_pluckStringLocked
                        ? (reading.Confidence >= 0.85f ? 2 : 3)
                        : 6;
                    if (_pendingAutoStringCount >= requiredFrames)
                    {
                        _stableAutoStringNumber = rawDetectedString;
                        _pluckStringLocked = true;
                        _trackedFrequencyHz = reading.FrequencyHz;
                        _outlierStreakCount = 0;
                        _pendingAutoStringNumber = null;
                        _pendingAutoStringCount = 0;
                    }
                }
            }
            else
            {
                _pluckStringLocked = true;
                _pendingAutoStringNumber = null;
                _pendingAutoStringCount = 0;
            }

            stabilizedAutoString = _stableAutoStringNumber;
        }

        // Continuity / outlier gate while turning the peg on the active string:
        // physical peg movement is smooth, so reject 1-3 frame >26-cent decay glitches before they cause sudden jumps.
        if (_trackedFrequencyHz > 0f)
        {
            double jumpCents = Math.Abs(1200.0 * Math.Log2(reading.FrequencyHz / _trackedFrequencyHz));
            if (jumpCents > 26.0)
            {
                if (_outlierStreakCount > 0 && Math.Abs(1200.0 * Math.Log2(reading.FrequencyHz / _outlierCandidateHz)) <= 20.0)
                {
                    _outlierStreakCount++;
                }
                else
                {
                    _outlierCandidateHz = reading.FrequencyHz;
                    _outlierStreakCount = 1;
                }

                if (_outlierStreakCount < 4)
                {
                    _lastSignalTimestamp = nowTimestamp;
                    return;
                }

                _trackedFrequencyHz = reading.FrequencyHz;
                _outlierStreakCount = 0;
            }
            else
            {
                _trackedFrequencyHz = _trackedFrequencyHz * 0.70f + reading.FrequencyHz * 0.30f;
                _outlierStreakCount = 0;
            }
        }
        else
        {
            _trackedFrequencyHz = reading.FrequencyHz;
        }

        _lastSignalTimestamp = nowTimestamp;
        _lastPitchReading = reading;

        RecomputeFromPitch(reading, "Живой сигнал", isSimulated: false, overrideAutoStringNumber: stabilizedAutoString);
        MaybeNotifyThrottled();
    }

    private void RecomputeFromPitch(
        LivePitchReading pitch,
        string sourceSummary,
        bool isSimulated = false,
        int? overrideAutoStringNumber = null)
    {
        if (!pitch.HasPitch || pitch.FrequencyHz <= 0f)
        {
            CurrentSnapshot = BuildIdleSnapshot(sourceSummary);
            return;
        }

        var pitchResult = new PitchDetectionResult(
            pitch.HasPitch,
            pitch.FrequencyHz,
            pitch.MidiNote,
            pitch.NoteName,
            pitch.PitchClass,
            pitch.CentsOffset,
            pitch.Confidence);

        var stringReading = !_isChromaticMode && _tunerEngine.LockedStringNumber is null && overrideAutoStringNumber is int stableString
            ? _tunerEngine.ProcessPitchForString(pitchResult, stableString)
            : _tunerEngine.ProcessPitch(pitchResult);

        if (_isChromaticMode)
        {
            double refA4 = Math.Clamp(_tunerEngine.ReferencePitchHz, 415.0, 466.0);
            double exactMidi = 69.0 + 12.0 * Math.Log2(pitch.FrequencyHz / refA4);
            int semitoneMidi = Math.Clamp((int)Math.Round(exactMidi), 12, 108);
            float rawCents = (float)Math.Clamp((exactMidi - semitoneMidi) * 100.0, -50.0, 50.0);
            string chromaticNoteName = NoteNameHelper.FormatMidiNote(semitoneMidi);
            float smoothedCents;
            lock (_stateLock)
            {
                if (_lastHistoryString != semitoneMidi || isSimulated)
                {
                    _pitchSmoother.Reset();
                    if (_lastHistoryString != semitoneMidi)
                    {
                        _historyBuffer.Clear();
                        _lastHistoryString = semitoneMidi;
                    }
                }

                smoothedCents = _pitchSmoother.Push(rawCents);
                _historyBuffer.Push(smoothedCents);
            }

            var inTune = Math.Abs(smoothedCents) <= _tunerEngine.InTuneToleranceCents;
            var direction = inTune
                ? TunerDirection.InTune
                : smoothedCents < 0f ? TunerDirection.Flat : TunerDirection.Sharp;

            var targetHz = refA4 * Math.Pow(2.0, (semitoneMidi - 69) / 12.0);

            CurrentSnapshot = new TunerDisplaySnapshot(
                HasSignal: true,
                IsChromaticMode: true,
                LockedStringNumber: null,
                DisplayNoteName: chromaticNoteName,
                TargetNoteName: stringReading.TargetNoteName,
                TargetStringNumber: stringReading.TargetStringNumber,
                TargetFrequencyHz: targetHz,
                DetectedFrequencyHz: pitch.FrequencyHz,
                CentsOffset: smoothedCents,
                IsInTune: inTune,
                Direction: direction,
                Confidence: pitch.Confidence,
                SourceSummary: sourceSummary);
            return;
        }

        float finalCents = stringReading.CentsOffset;
        bool finalInTune = stringReading.IsInTune;
        TunerDirection finalDirection = stringReading.Direction;
        if (stringReading.HasSignal)
        {
            bool outOfFineRange = Math.Abs(stringReading.RawCentsDeviation) > 55f;
            lock (_stateLock)
            {
                if (_lastHistoryString != stringReading.TargetStringNumber)
                {
                    _pitchSmoother.Reset();
                    _historyBuffer.Clear();
                    _lastHistoryString = stringReading.TargetStringNumber;
                }
                else if (isSimulated)
                {
                    _pitchSmoother.Reset();
                }

                finalCents = isSimulated && outOfFineRange
                    ? stringReading.CentsOffset
                    : _pitchSmoother.Push(stringReading.CentsOffset);
                _historyBuffer.Push(finalCents);
            }

            finalInTune = !outOfFineRange
                && Math.Abs(finalCents) <= _tunerEngine.InTuneToleranceCents;
            finalDirection = finalInTune
                ? TunerDirection.InTune
                : finalCents < 0f ? TunerDirection.Flat : TunerDirection.Sharp;

            bool speakerBleedActive = !isSimulated
                && Volatile.Read(ref _suppressedReferenceString) == stringReading.TargetStringNumber
                && _timeProvider.GetTimestamp() < Volatile.Read(ref _suppressAutoConfirmUntilTimestamp);

            if (finalInTune && !speakerBleedActive)
            {
                if (isSimulated)
                {
                    MarkStringTuned(stringReading.TargetStringNumber);
                }
                else
                {
                    if (_inTuneStreakString == stringReading.TargetStringNumber)
                    {
                        _inTuneStreakCount++;
                    }
                    else
                    {
                        _inTuneStreakString = stringReading.TargetStringNumber;
                        _inTuneStreakCount = 1;
                    }

                    if (_inTuneStreakCount >= REQUIRED_STABLE_READINGS)
                    {
                        MarkStringTuned(stringReading.TargetStringNumber);
                    }
                }
            }
            else if (_inTuneStreakString == stringReading.TargetStringNumber)
            {
                _inTuneStreakCount = 0;
            }
        }

        CurrentSnapshot = new TunerDisplaySnapshot(
            HasSignal: stringReading.HasSignal,
            IsChromaticMode: false,
            LockedStringNumber: _tunerEngine.LockedStringNumber,
            DisplayNoteName: stringReading.TargetNoteName,
            TargetNoteName: stringReading.TargetNoteName,
            TargetStringNumber: stringReading.TargetStringNumber,
            TargetFrequencyHz: stringReading.TargetFrequencyHz,
            DetectedFrequencyHz: stringReading.DetectedFrequencyHz,
            CentsOffset: finalCents,
            IsInTune: finalInTune,
            Direction: finalDirection,
            Confidence: stringReading.Confidence,
            SourceSummary: sourceSummary);
    }

    private void MarkStringTuned(int stringNumber)
    {
        bool added;
        bool completedAll;
        lock (_stateLock)
        {
            added = _tunedStrings.Add(stringNumber);
            if (added)
            {
                Volatile.Write(ref _tunedStringsSnapshot, _tunedStrings.ToFrozenSet());
            }

            completedAll = _tunedStrings.Count >= 6;
        }

        if (added && EnableConfirmationChime && _outputService is not null)
        {
            _ = PlayConfirmationChimeAsync(completedAll);
        }
    }

    private void ResetAutoHysteresis()
    {
        _stableAutoStringNumber = null;
        _pendingAutoStringNumber = null;
        _pendingAutoStringCount = 0;
        _inTuneStreakString = null;
        _inTuneStreakCount = 0;
        _prevFrameRmsDb = -100f;
        _pluckPeakRmsDb = -100f;
        _pluckOnsetTimestamp = null;
        _pluckStringLocked = false;
        _trackedFrequencyHz = 0f;
        _outlierCandidateHz = 0f;
        _outlierStreakCount = 0;
        lock (_stateLock)
        {
            _pitchSmoother.Reset();
            _historyBuffer.Clear();
            _lastHistoryString = -1;
        }
    }

    private TunerDisplaySnapshot BuildIdleSnapshot(string sourceSummary)
    {
        var locked = _tunerEngine.LockedStringNumber;
        if (!_isChromaticMode && locked is >= 1 and <= 6)
        {
            var idx = GuitarTunerTuning.StringNumberToIndex(locked.Value);
            var baseHz = _tunerEngine.Tuning.StringFrequenciesHzLowToHigh[idx];
            var hz = _tunerEngine.ScaleFrequency(baseHz);
            var (_, noteName, _, _) = GuitarNoteFrequencies.FrequencyToPitchInfo(baseHz);
            return new TunerDisplaySnapshot(
                false,
                false,
                locked,
                noteName,
                noteName,
                locked.Value,
                hz,
                0f,
                0f,
                false,
                TunerDirection.None,
                0f,
                sourceSummary);
        }

        return new TunerDisplaySnapshot(
            false,
            _isChromaticMode,
            null,
            _isChromaticMode ? "--" : "6E",
            "E2",
            6,
            _tunerEngine.ScaleFrequency(_tunerEngine.Tuning.StringFrequenciesHzLowToHigh[0]),
            0f,
            0f,
            false,
            TunerDirection.None,
            0f,
            sourceSummary);
    }

    private void MaybeNotifyThrottled(bool force = false)
    {
        var now = Stopwatch.GetTimestamp();
        if (!force && _lastUiNotifyTimestamp != 0 && Stopwatch.GetElapsedTime(_lastUiNotifyTimestamp).TotalMilliseconds < 45.0)
        {
            return;
        }

        _lastUiNotifyTimestamp = now;
        StateChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        await StopListeningAsync();
        if (_liveSession is not null)
        {
            await _liveSession.DisposeAsync();
            _liveSession = null;
        }
    }
}
