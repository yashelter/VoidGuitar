using System.Globalization;
using Android.Content;
using Android.Media;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using AudioDeviceInfo = VoidGuitar.Audio.Abstractions.AudioDeviceInfo;
using AndroidAudioDeviceInfo = Android.Media.AudioDeviceInfo;

namespace VoidGuitar.Mobile.Platforms.Android;

/// <summary>
/// Low-latency Android audio capture service using <see cref="AudioRecord"/> with
/// <see cref="AudioSource.Unprocessed"/> preferred (falling back to <see cref="AudioSource.VoiceRecognition"/>)
/// to bypass speech noise suppression and AGC that distort guitar sustain.
/// </summary>
public sealed class AndroidAudioInputService : IAudioInputService
{
    private const int FrameSampleCount = 1024;

    private readonly SignalLevelAnalyzer _levelAnalyzer = new();
    private readonly Lock _sync = new();

    private AudioManager? _audioManager;
    private HotPlugCallback? _deviceCallback;
    private AudioRecord? _audioRecord;
    private CancellationTokenSource? _captureCts;
    private Thread? _captureThread;
    private float[] _captureBuffer = new float[FrameSampleCount];
    private string? _selectedDeviceId;
    private int _preferredSampleRate = 48000;
    private bool _disposed;

    public AudioDeviceInfo? SelectedDevice { get; private set; }
    public AudioInputStatus Status { get; private set; } = AudioInputStatus.Stopped;
    public SignalLevelMetrics CurrentLevel { get; private set; } = SignalLevelMetrics.Silence;
    public int SampleRate { get; private set; } = 48000;

    public event Action<AudioFrame>? AudioFrameReceived;
    public event Action<AudioInputStatus>? StatusChanged;

    public Task<IReadOnlyList<AudioDeviceInfo>> GetInputDevicesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        AudioManager? manager = EnsureAudioManager();
        if (manager is null)
        {
            return Task.FromResult<IReadOnlyList<AudioDeviceInfo>>([]);
        }

        AndroidAudioDeviceInfo[]? nativeDevices = manager.GetDevices(GetDevicesTargets.Inputs);
        if (nativeDevices is null || nativeDevices.Length == 0)
        {
            return Task.FromResult<IReadOnlyList<AudioDeviceInfo>>([]);
        }

        var devices = new List<AudioDeviceInfo>(nativeDevices.Length);
        bool defaultAssigned = false;

        foreach (AndroidAudioDeviceInfo native in nativeDevices)
        {
            if (native is null || !native.IsSource)
            {
                continue;
            }

            AudioDeviceKind kind = MapDeviceKind(native.Type);
            int[]? rates = native.GetSampleRates();
            int defaultRate = PickPreferredRate(rates);
            int[]? channelCounts = native.GetChannelCounts();
            int maxChannels = channelCounts is { Length: > 0 } ? channelCounts.Max() : 1;

            bool isDefault = !defaultAssigned && native.Type == AudioDeviceType.BuiltinMic;
            if (isDefault)
            {
                defaultAssigned = true;
            }

            string rawName = native.ProductName?.Trim() ?? string.Empty;
            string typeLabel = kind == AudioDeviceKind.AudioInterface ? "Audio Interface" : "Microphone";
            string name = string.IsNullOrWhiteSpace(rawName)
                ? $"{typeLabel} ({native.Type})"
                : $"{rawName} ({native.Type})";

            devices.Add(new AudioDeviceInfo(
                Id: native.Id.ToString(CultureInfo.InvariantCulture),
                Name: name,
                Kind: kind,
                DefaultSampleRate: defaultRate,
                MaxChannels: Math.Max(1, maxChannels),
                IsDefault: isDefault));
        }

        if (!defaultAssigned && devices.Count > 0)
        {
            devices[0] = devices[0] with { IsDefault = true };
        }

        lock (_sync)
        {
            if (SelectedDevice is null || !devices.Any(d => string.Equals(d.Id, SelectedDevice.Id, StringComparison.Ordinal)))
            {
                SelectedDevice = devices.FirstOrDefault(d => d.IsDefault) ?? devices.FirstOrDefault();
                _selectedDeviceId = SelectedDevice?.Id;
            }
        }

        return Task.FromResult<IReadOnlyList<AudioDeviceInfo>>(devices);
    }

    public async Task<bool> SelectDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        IReadOnlyList<AudioDeviceInfo> devices = await GetInputDevicesAsync(cancellationToken);
        AudioDeviceInfo? match = devices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.Ordinal));
        if (match is null)
        {
            return false;
        }

        bool shouldRestart;
        int rate;
        lock (_sync)
        {
            SelectedDevice = match;
            _selectedDeviceId = match.Id;
            shouldRestart = Status == AudioInputStatus.Running;
            rate = _preferredSampleRate;
        }

        if (shouldRestart)
        {
            await StopAsync(cancellationToken);
            await StartAsync(rate, cancellationToken);
        }

        return true;
    }

    public async Task StartAsync(int preferredSampleRate = 48000, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (preferredSampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(preferredSampleRate));
        }

        PermissionStatus permission = await EnsureMicrophonePermissionAsync(cancellationToken);
        if (permission != PermissionStatus.Granted)
        {
            await StopInternalAsync(AudioInputStatus.PermissionDenied);
            return;
        }

        IReadOnlyList<AudioDeviceInfo> devices = await GetInputDevicesAsync(cancellationToken);
        if (devices.Count == 0)
        {
            await StopInternalAsync(AudioInputStatus.DeviceDisconnected);
            return;
        }

        AudioManager? manager = EnsureAudioManager();
        if (manager is null)
        {
            await StopInternalAsync(AudioInputStatus.Faulted);
            return;
        }

        using (new AudioStatusScope(_sync, this, StatusChanged))
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (Status == AudioInputStatus.Running)
            {
                return;
            }

            _preferredSampleRate = preferredSampleRate;
            EnsureDeviceCallbackLocked(manager);

            AndroidAudioDeviceInfo? targetNativeDevice = FindNativeDevice(manager, _selectedDeviceId);
            if (_selectedDeviceId is not null && targetNativeDevice is null)
            {
                // Previously selected USB/external device is no longer present; fall back to default if available,
                // or signal disconnection if there is no valid target.
                SelectedDevice = devices.FirstOrDefault(d => d.IsDefault) ?? devices.FirstOrDefault();
                _selectedDeviceId = SelectedDevice?.Id;
                targetNativeDevice = FindNativeDevice(manager, _selectedDeviceId);
            }

            if (!TryCreateAudioRecord(manager, preferredSampleRate, targetNativeDevice, out AudioRecord? record, out int actualSampleRate, out bool pcm16))
            {
                Status = AudioInputStatus.DeviceDisconnected;
                return;
            }

            try
            {
                record!.StartRecording();
            }
            catch (Exception)
            {
                try
                {
                    record?.Release();
                    record?.Dispose();
                }
                catch
                {
                }

                Status = AudioInputStatus.Faulted;
                return;
            }

            _audioRecord = record;
            SampleRate = actualSampleRate;
            CurrentLevel = SignalLevelMetrics.Silence;

            if (_captureBuffer.Length != FrameSampleCount)
            {
                _captureBuffer = new float[FrameSampleCount];
            }

            var cts = new CancellationTokenSource();
            _captureCts = cts;
            Status = AudioInputStatus.Running;

            var thread = new Thread(() => CaptureLoop(record, actualSampleRate, pcm16, cts.Token))
            {
                IsBackground = true,
                Name = "VoidGuitar.AndroidAudioIn",
                Priority = System.Threading.ThreadPriority.Highest
            };
            _captureThread = thread;
            thread.Start();
        }
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return StopInternalAsync(AudioInputStatus.Stopped);
    }

    private Task StopInternalAsync(AudioInputStatus targetStatus)
    {
        AudioRecord? record;
        CancellationTokenSource? cts;
        Thread? thread;

        using (new AudioStatusScope(_sync, this, StatusChanged))
        {
            record = _audioRecord;
            cts = _captureCts;
            thread = _captureThread;
            _audioRecord = null;
            _captureCts = null;
            _captureThread = null;
            CurrentLevel = SignalLevelMetrics.Silence;

            if (Status == AudioInputStatus.Running || targetStatus != AudioInputStatus.Stopped)
            {
                Status = targetStatus;
            }
        }

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
            }
        }

        if (record is not null)
        {
            try
            {
                if (record.RecordingState == RecordState.Recording)
                {
                    record.Stop();
                }
            }
            catch
            {
            }
        }

        if (thread is not null && thread != Thread.CurrentThread)
        {
            thread.Join(TimeSpan.FromMilliseconds(500));
        }

        if (record is not null)
        {
            try
            {
                record.Release();
                record.Dispose();
            }
            catch
            {
            }
        }

        cts?.Dispose();
        return Task.CompletedTask;
    }

    private void CaptureLoop(AudioRecord record, int sampleRate, bool pcm16, CancellationToken ct)
    {
        const float PCM16_SCALE = 1f / 32768;
        short[]? shorts = pcm16 ? new short[FrameSampleCount] : null;
        long samplePosition = 0;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                int read = shorts is null
                    ? record.Read(_captureBuffer, 0, _captureBuffer.Length, (int)AudioRecordReadOptions.Blocking)
                    : record.Read(shorts, 0, shorts.Length);
                if (shorts is not null)
                {
                    for (int i = 0; i < read; i++)
                    {
                        _captureBuffer[i] = shorts[i] * PCM16_SCALE;
                    }
                }

                if (read > 0)
                {
                    ReadOnlySpan<float> span = _captureBuffer.AsSpan(0, read);
                    CurrentLevel = _levelAnalyzer.Analyze(span);

                    var frame = new AudioFrame(
                        new ReadOnlyMemory<float>(_captureBuffer, 0, read),
                        sampleRate,
                        samplePosition);

                    samplePosition += read;
                    AudioFrameReceived?.Invoke(frame);
                }
                else if (read < 0)
                {
                    if (!ct.IsCancellationRequested)
                    {
                        AudioInputStatus failureStatus = read == (int)RecordStatus.ErrorDeadObject
                            ? AudioInputStatus.DeviceDisconnected
                            : AudioInputStatus.Faulted;

                        _ = Task.Run(() => StopInternalAsync(failureStatus));
                    }

                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!ct.IsCancellationRequested)
            {
                _ = Task.Run(() => StopInternalAsync(AudioInputStatus.Faulted));
            }
        }
    }

    private static bool TryCreateAudioRecord(
        AudioManager manager,
        int preferredSampleRate,
        AndroidAudioDeviceInfo? preferredDevice,
        out AudioRecord? audioRecord,
        out int actualSampleRate,
        out bool pcm16)
    {
        string? unprocessedSupport = manager.GetProperty(AudioManager.PropertySupportAudioSourceUnprocessed);
        bool supportsUnprocessed = string.Equals(unprocessedSupport, "true", StringComparison.OrdinalIgnoreCase);

        ReadOnlySpan<AudioSource> sources = supportsUnprocessed
            ? [AudioSource.Unprocessed, AudioSource.VoiceRecognition, AudioSource.Mic]
            : [AudioSource.VoiceRecognition, AudioSource.Mic];

        int[] candidateRates = [preferredSampleRate, 48000, 44100];

        ReadOnlySpan<Encoding> encodings = [Encoding.PcmFloat, Encoding.Pcm16bit];
        foreach (Encoding encoding in encodings)
        {
            foreach (int rate in candidateRates.Distinct())
            {
                int minBytes = AudioRecord.GetMinBufferSize(rate, ChannelIn.Mono, encoding);
                if (minBytes <= 0)
                {
                    continue;
                }

                int frameBytes = FrameSampleCount * (encoding == Encoding.PcmFloat ? sizeof(float) : sizeof(short));
                int targetBytes = Math.Max(minBytes * 2, frameBytes * 4);

                foreach (AudioSource source in sources)
                {
                    AudioRecord? candidate = null;
                    try
                    {
                        candidate = new AudioRecord(source, rate, ChannelIn.Mono, encoding, targetBytes);
                        if (candidate.State == State.Initialized)
                        {
                            if (preferredDevice is not null)
                            {
                                candidate.SetPreferredDevice(preferredDevice);
                            }

                            audioRecord = candidate;
                            actualSampleRate = candidate.SampleRate > 0 ? candidate.SampleRate : rate;
                            pcm16 = encoding == Encoding.Pcm16bit;
                            return true;
                        }

                        candidate.Release();
                        candidate.Dispose();
                    }
                    catch
                    {
                        try
                        {
                            candidate?.Release();
                            candidate?.Dispose();
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }

        audioRecord = null;
        actualSampleRate = preferredSampleRate;
        pcm16 = false;
        return false;
    }

    private static async Task<PermissionStatus> EnsureMicrophonePermissionAsync(CancellationToken cancellationToken)
    {
        PermissionStatus status = await MainThread.InvokeOnMainThreadAsync(Permissions.CheckStatusAsync<Permissions.Microphone>)
            .WaitAsync(cancellationToken);

        if (status == PermissionStatus.Granted)
        {
            return status;
        }

        return await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<Permissions.Microphone>)
            .WaitAsync(cancellationToken);
    }

    private AudioManager? EnsureAudioManager()
    {
        if (_audioManager is not null)
        {
            return _audioManager;
        }

        _audioManager = AudioManager.FromContext(global::Android.App.Application.Context)
            ?? (AudioManager?)global::Android.App.Application.Context.GetSystemService(Context.AudioService);
        return _audioManager;
    }

    private void EnsureDeviceCallbackLocked(AudioManager manager)
    {
        if (_deviceCallback is not null)
        {
            return;
        }

        _deviceCallback = new HotPlugCallback(this);
        manager.RegisterAudioDeviceCallback(_deviceCallback, null);
    }

    private void OnDevicesRemoved(AndroidAudioDeviceInfo[]? removedDevices)
    {
        if (removedDevices is null || removedDevices.Length == 0)
        {
            return;
        }

        bool selectedRemoved = false;
        lock (_sync)
        {
            if (Status != AudioInputStatus.Running || string.IsNullOrEmpty(_selectedDeviceId))
            {
                return;
            }

            foreach (AndroidAudioDeviceInfo dev in removedDevices)
            {
                if (dev is not null && string.Equals(dev.Id.ToString(CultureInfo.InvariantCulture), _selectedDeviceId, StringComparison.Ordinal))
                {
                    selectedRemoved = true;
                    break;
                }
            }
        }

        if (selectedRemoved)
        {
            _ = Task.Run(() => StopInternalAsync(AudioInputStatus.DeviceDisconnected));
        }
    }

    private static AndroidAudioDeviceInfo? FindNativeDevice(AudioManager manager, string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || !int.TryParse(deviceId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numericId))
        {
            return null;
        }

        AndroidAudioDeviceInfo[]? devices = manager.GetDevices(GetDevicesTargets.Inputs);
        return devices?.FirstOrDefault(d => d is not null && d.IsSource && d.Id == numericId);
    }

    private static AudioDeviceKind MapDeviceKind(AudioDeviceType type)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && type == AudioDeviceType.UsbHeadset)
        {
            return AudioDeviceKind.AudioInterface;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(31) && type == AudioDeviceType.RemoteSubmix)
        {
            return AudioDeviceKind.Virtual;
        }

        return type switch
        {
            AudioDeviceType.UsbDevice => AudioDeviceKind.AudioInterface,
            AudioDeviceType.UsbAccessory => AudioDeviceKind.AudioInterface,
            AudioDeviceType.LineAnalog => AudioDeviceKind.AudioInterface,
            AudioDeviceType.LineDigital => AudioDeviceKind.AudioInterface,
            AudioDeviceType.AuxLine => AudioDeviceKind.AudioInterface,
            _ => AudioDeviceKind.Microphone
        };
    }

    private static int PickPreferredRate(int[]? rates)
    {
        if (rates is null || rates.Length == 0)
        {
            return 48000;
        }

        if (Array.IndexOf(rates, 48000) >= 0)
        {
            return 48000;
        }

        if (Array.IndexOf(rates, 44100) >= 0)
        {
            return 44100;
        }

        return rates[0] > 0 ? rates[0] : 48000;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopInternalAsync(AudioInputStatus.Stopped);

        if (_audioManager is not null && _deviceCallback is not null)
        {
            try
            {
                _audioManager.UnregisterAudioDeviceCallback(_deviceCallback);
            }
            catch
            {
            }

            _deviceCallback.Dispose();
            _deviceCallback = null;
        }
    }

    private sealed class HotPlugCallback(AndroidAudioInputService owner) : AudioDeviceCallback
    {
        public override void OnAudioDevicesRemoved(AndroidAudioDeviceInfo[]? removedDevices)
        {
            owner.OnDevicesRemoved(removedDevices);
        }
    }
}
