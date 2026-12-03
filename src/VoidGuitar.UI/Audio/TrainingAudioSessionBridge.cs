using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Storage;
using VoidGuitar.Storage.Repositories;
using AudioVerificationMode = VoidGuitar.Audio.ChordVerificationMode;

namespace VoidGuitar.UI.Audio;

/// <summary>
/// Shared audio session & preview helper for training modules (T1.5 Chords, T1.6 Theory, T1.8 Exercises).
/// Safely no-ops when native audio services are not registered in design-time or headless hosts.
/// </summary>
public sealed class TrainingAudioSessionBridge : IAsyncDisposable
{
    private readonly IAudioInputService? _inputService;
    private readonly IAudioOutputService? _outputService;
    private readonly MetronomeUiController? _metronomeController;
    private readonly ISettingsRepository? _settingsRepository;
    private LiveAudioAnalysisSession? _liveSession;

    public TrainingAudioSessionBridge(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _inputService = services.GetService<IAudioInputService>();
        _outputService = services.GetService<IAudioOutputService>();
        _metronomeController = services.GetService<MetronomeUiController>();
        _settingsRepository = services.GetService<ISettingsRepository>();
    }

    public bool HasAudioInput => _inputService is not null;
    public bool HasAudioOutput => _outputService is not null;
    public bool IsManualOnlyMode { get; private set; }
    public bool IsLiveRunning => _liveSession is not null && _inputService?.Status == AudioInputStatus.Running;
    public AudioInputStatus InputStatus => _inputService?.Status ?? AudioInputStatus.Stopped;
    public LiveAudioAnalysisSession? LiveSession => _liveSession;

    public async Task<LiveAudioAnalysisSession?> StartSessionAsync(
        AudioAnalysisMode mode,
        ChordRecognitionTarget? targetChord = null,
        AudioVerificationMode verificationMode = AudioVerificationMode.Fast,
        ArpeggioChordChecker? arpeggioChecker = null,
        CancellationToken cancellationToken = default)
    {
        if (_inputService is null)
        {
            return null;
        }

        DeviceSettings deviceSettings = await LoadDeviceSettingsAsync(cancellationToken);
        if (deviceSettings.InputMode == AudioSourceMode.ManualOnly)
        {
            IsManualOnlyMode = true;
            if (_liveSession is not null && _inputService.Status == AudioInputStatus.Running)
            {
                await _liveSession.StopAsync(cancellationToken);
            }

            return null;
        }

        IsManualOnlyMode = false;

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

        _liveSession.ApplyCalibration(
            deviceSettings.NoiseFloorDb,
            deviceSettings.NoiseGateMarginDb,
            deviceSettings.OnsetSensitivity,
            deviceSettings.ConfidenceThreshold,
            useMetronomeBlanking: !deviceSettings.UseHeadphoneMode);

        _liveSession.Mode = mode;
        _liveSession.TargetChord = targetChord;
        _liveSession.VerificationMode = verificationMode;
        _liveSession.ArpeggioChecker = arpeggioChecker;
        _liveSession.Reset();

        await _liveSession.StartAsync(48000, cancellationToken);
        return _liveSession;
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
                StorageDefaults.DefaultLocalUserId,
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

    public async Task StopSessionAsync(CancellationToken cancellationToken = default)
    {
        if (_liveSession is not null)
        {
            await _liveSession.StopAsync(cancellationToken);
        }
    }

    public async Task PreviewChordShapeAsync(
        Chord chord,
        ChordShape shape,
        Tuning? tuning = null,
        int capoFret = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chord);
        ArgumentNullException.ThrowIfNull(shape);

        if (_outputService is null || _metronomeController is null)
        {
            return;
        }

        _outputService.SetOutputSource(_metronomeController.OutputMixer);
        if (!_outputService.IsRunning)
        {
            await _outputService.StartAsync(cancellationToken: cancellationToken);
        }

        var freqs = shape.GetFrequenciesHz(tuning ?? Tuning.Standard, capoFret);
        if (freqs.Count > 0)
        {
            _metronomeController.PreviewSynthesizer.TriggerFrequencies(
                freqs.ToArray(),
                _outputService.SampleRate,
                _outputService.SamplePosition);
        }
    }

    public async Task PreviewFrequenciesSequenceAsync(
        IReadOnlyList<double> frequenciesHz,
        double stepIntervalSeconds = 0.30,
        CancellationToken cancellationToken = default)
    {
        if (_outputService is null || _metronomeController is null || frequenciesHz.Count == 0)
        {
            return;
        }

        _outputService.SetOutputSource(_metronomeController.OutputMixer);
        if (!_outputService.IsRunning)
        {
            await _outputService.StartAsync(cancellationToken: cancellationToken);
        }

        _metronomeController.PreviewSynthesizer.TriggerSequence(
            frequenciesHz.ToArray(),
            stepIntervalSeconds,
            _outputService.SampleRate,
            _outputService.SamplePosition);
    }

    public async Task PreviewNoteHzAsync(double frequencyHz, CancellationToken cancellationToken = default)
    {
        if (_metronomeController is not null)
        {
            await _metronomeController.PreviewNoteAsync(frequencyHz, cancellationToken);
        }
    }

    public static ChordRecognitionTarget BuildChordTarget(
        Chord chord,
        ChordShape shape,
        Tuning? tuning = null,
        int capoFret = 0)
    {
        ArgumentNullException.ThrowIfNull(chord);
        ArgumentNullException.ThrowIfNull(shape);

        if (capoFret == 0 && tuning is null && ChordRecognitionCatalog.TryGet(chord.Symbol, out var preset) && preset is not null)
        {
            return preset;
        }

        var activeTuning = tuning ?? Tuning.Standard;
        var required = chord.Notes.Select(n => (int)n).ToArray();
        var bassPc = shape.BassString.HasValue
            ? shape.Positions.FirstOrDefault(p => p.StringNumber == shape.BassString.Value) is { IsSounding: true } bp
                ? (int)activeTuning.GetPitchClass(bp.StringNumber, bp.Fret, capoFret)
                : (int)chord.RootNote
            : (int)chord.RootNote;

        var qualityList = new List<int>();
        var forbiddenList = new List<int>();
        var root = (int)chord.RootNote;

        if (chord.Type is ChordType.Minor or ChordType.Minor7)
        {
            qualityList.Add((root + 3) % 12);
            forbiddenList.Add((root + 4) % 12);
        }
        else if (chord.Type is ChordType.Major or ChordType.Major7 or ChordType.Dominant7)
        {
            qualityList.Add((root + 4) % 12);
            forbiddenList.Add((root + 3) % 12);
        }

        var mutedHz = shape.MutedStrings
            .Where(s => s >= 1 && s <= activeTuning.StringCount)
            .Select(s => activeTuning.GetFrequencyHz(s, 0, capoFret))
            .ToArray();

        return ChordRecognitionTarget.FromPitchClasses(
            chord.Symbol,
            root,
            bassPc,
            required,
            qualityList.ToArray(),
            forbiddenList.ToArray(),
            mutedHz);
    }

    public ArpeggioChordChecker CreateArpeggioChecker(
        Chord chord,
        ChordShape shape,
        Tuning? tuning = null,
        int capoFret = 0)
    {
        ArgumentNullException.ThrowIfNull(chord);
        ArgumentNullException.ThrowIfNull(shape);

        var activeTuning = tuning ?? Tuning.Standard;
        var expectedMidiLowToHigh = new int?[6];

        // Index 0 = 6th string (lowest), Index 5 = 1st string (highest)
        for (var i = 0; i < 6; i++)
        {
            var stringNumber = 6 - i;
            var pos = shape.Positions.FirstOrDefault(p => p.StringNumber == stringNumber);
            if (pos is not null && pos.IsSounding && stringNumber <= activeTuning.StringCount)
            {
                expectedMidiLowToHigh[i] = activeTuning.GetMidiNote(stringNumber, pos.Fret, capoFret);
            }
            else
            {
                expectedMidiLowToHigh[i] = null;
            }
        }

        return new ArpeggioChordChecker(
            chord.Symbol,
            expectedMidiLowToHigh,
            _liveSession?.NoiseCalibrator,
            _metronomeController?.BlankingWindow);
    }

    public async ValueTask DisposeAsync()
    {
        if (_liveSession is not null)
        {
            await _liveSession.DisposeAsync();
            _liveSession = null;
        }
    }
}
