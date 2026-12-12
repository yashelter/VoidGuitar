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

public sealed record TunerTuningPreset(
    string Key,
    string Label,
    string ShortLabel,
    GuitarTunerTuning Tuning,
    bool IsCustom = false);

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
        new("standard", "Стандарт (E A D G B E)", "Standard", GuitarTunerTuning.Standard),
        new("drop-d", "Drop D (D A D G B E)", "Drop D", GuitarTunerTuning.DropD),
        new("eb", "Eb (на полтона ниже)", "Eb", GuitarTunerTuning.HalfStepDown),
        new("open-g", "Open G (D G D G B D)", "Open G", GuitarTunerTuning.OpenG),
        new("dadgad", "DADGAD (D A D G A D)", "DADGAD", GuitarTunerTuning.Dadgad)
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
    private readonly HashSet<int> _tunedStrings = [];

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
    public IReadOnlySet<int> TunedStrings => _tunedStrings;
    private const int REQUIRED_STABLE_READINGS = 2;
    public int TuningProgress => Math.Min(100, _inTuneStreakCount * 100 / REQUIRED_STABLE_READINGS);
    public bool AllStringsTuned => _tunedStrings.Count == 6;
    public bool EnableConfirmationChime { get; set; } = true;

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
            var hz = _tunerEngine.Tuning.StringFrequenciesHzLowToHigh[i];
            var (_, noteName, _, _) = GuitarNoteFrequencies.FrequencyToPitchInfo(hz);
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
            _tunerEngine.MinimumPitchConfidence = Math.Clamp((float)deviceSettings.ConfidenceThreshold, 0.40f, 0.95f);

            _liveSession.Mode = AudioAnalysisMode.TunerOnly;
            _liveSession.Reset();
            _lastPitchReading = default;
            _lastSignalTimestamp = null;
            ResetAutoHysteresis();

            await _liveSession.StartAsync(48000, cancellationToken);
            IsListening = true;
            CurrentSnapshot = BuildIdleSnapshot("Слушаю микрофон...");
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

    public async Task StopListeningAsync(CancellationToken cancellationToken = default)
    {
        if (_liveSession is not null)
        {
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
                // Ignore stop failures during modal teardown
            }
        }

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
        _tunedStrings.Clear();
        _inTuneStreakString = null;
        _inTuneStreakCount = 0;
        StateChanged?.Invoke();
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
        _tunedStrings.Clear();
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
                _presets.Add(new TunerTuningPreset(tuning.Id, label, tuning.Name, tunerTuning, IsCustom: true));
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
        var preset = new TunerTuningPreset(id, trimmed, trimmed, tunerTuning, IsCustom: true);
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

    public Task PlayReferenceToneAsync(int stringNumber, CancellationToken cancellationToken = default) =>
        PlayReferenceToneInternalAsync(stringNumber, durationSeconds: 1.8, cancellationToken);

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

    private async Task PlayConfirmationChimeAsync(int stringNumber)
    {
        try
        {
            await PlayReferenceToneInternalAsync(stringNumber, durationSeconds: 0.28, CancellationToken.None);
        }
        catch
        {
            // Ignore audio output errors for optional confirmation chime.
        }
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

        _lastSignalTimestamp = _timeProvider.GetTimestamp();
        _lastPitchReading = reading;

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
                if (reading.Confidence >= 0.80f)
                {
                    _stableAutoStringNumber = rawDetectedString;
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
                if (_pendingAutoStringNumber == rawDetectedString)
                {
                    _pendingAutoStringCount++;
                }
                else
                {
                    _pendingAutoStringNumber = rawDetectedString;
                    _pendingAutoStringCount = 1;
                }

                var requiredFrames = reading.Confidence >= 0.88f ? 2 : 3;
                if (_pendingAutoStringCount >= requiredFrames)
                {
                    _stableAutoStringNumber = rawDetectedString;
                    _pendingAutoStringNumber = null;
                    _pendingAutoStringCount = 0;
                }
            }
            else
            {
                _pendingAutoStringNumber = null;
                _pendingAutoStringCount = 0;
            }

            stabilizedAutoString = _stableAutoStringNumber;
        }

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
            var clampedCents = Math.Clamp(pitch.CentsOffset, -50f, 50f);
            var inTune = Math.Abs(pitch.CentsOffset) <= InTuneToleranceCents;
            var direction = inTune
                ? TunerDirection.InTune
                : pitch.CentsOffset < 0f ? TunerDirection.Flat : TunerDirection.Sharp;

            var semitoneMidi = pitch.MidiNote;
            var targetHz = semitoneMidi > 0 ? GuitarNoteFrequencies.MidiToFrequency(semitoneMidi) : stringReading.TargetFrequencyHz;

            CurrentSnapshot = new TunerDisplaySnapshot(
                HasSignal: true,
                IsChromaticMode: true,
                LockedStringNumber: null,
                DisplayNoteName: pitch.NoteName,
                TargetNoteName: stringReading.TargetNoteName,
                TargetStringNumber: stringReading.TargetStringNumber,
                TargetFrequencyHz: targetHz,
                DetectedFrequencyHz: pitch.FrequencyHz,
                CentsOffset: clampedCents,
                IsInTune: inTune,
                Direction: direction,
                Confidence: pitch.Confidence,
                SourceSummary: sourceSummary);
            return;
        }

        if (stringReading.HasSignal)
        {
            if (stringReading.IsInTune)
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
            CentsOffset: stringReading.CentsOffset,
            IsInTune: stringReading.IsInTune,
            Direction: stringReading.Direction,
            Confidence: stringReading.Confidence,
            SourceSummary: sourceSummary);
    }

    private void MarkStringTuned(int stringNumber)
    {
        if (_tunedStrings.Add(stringNumber) && EnableConfirmationChime && _outputService is not null)
        {
            _ = PlayConfirmationChimeAsync(stringNumber);
        }
    }

    private void ResetAutoHysteresis()
    {
        _stableAutoStringNumber = null;
        _pendingAutoStringNumber = null;
        _pendingAutoStringCount = 0;
        _inTuneStreakString = null;
        _inTuneStreakCount = 0;
    }

    private TunerDisplaySnapshot BuildIdleSnapshot(string sourceSummary)
    {
        var locked = _tunerEngine.LockedStringNumber;
        if (!_isChromaticMode && locked is >= 1 and <= 6)
        {
            var idx = GuitarTunerTuning.StringNumberToIndex(locked.Value);
            var hz = _tunerEngine.Tuning.StringFrequenciesHzLowToHigh[idx];
            var (_, noteName, _, _) = GuitarNoteFrequencies.FrequencyToPitchInfo(hz);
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
            _tunerEngine.Tuning.StringFrequenciesHzLowToHigh[0],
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
