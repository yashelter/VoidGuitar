using System.Runtime.InteropServices;
using AudioToolbox;
using AVFoundation;
using Foundation;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Mobile.Platforms.iOS;

/// <summary>
/// Low-latency iOS audio capture service using <see cref="AVAudioEngine"/> and
/// <see cref="AVAudioSession"/> in <see cref="AVAudioSessionCategory.PlayAndRecord"/>
/// with <see cref="AVAudioSessionMode.Measurement"/> to disable system AGC/noise suppression.
/// </summary>
public sealed class IosAudioInputService : IAudioInputService
{
    private const int TapBufferSizeFrames = 1024;

    private readonly SignalLevelAnalyzer _levelAnalyzer = new();
    private readonly Lock _sync = new();

    private AVAudioEngine? _engine;
    private NSObject? _routeObserver;
    private float[] _captureBuffer = new float[TapBufferSizeFrames * 4];
    private float[] _channelScratch = new float[TapBufferSizeFrames * 4];
    private string? _selectedDeviceId;
    private int _preferredSampleRate = 48000;
    private long _samplePosition;
    private bool _tapInstalled;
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

        AVAudioSession session = AVAudioSession.SharedInstance();
        ConfigureSessionCategory(session, _preferredSampleRate);

        AVAudioSessionPortDescription[]? ports = session.AvailableInputs;
        if (ports is null || ports.Length == 0)
        {
            return Task.FromResult<IReadOnlyList<AudioDeviceInfo>>([]);
        }

        string? currentRouteInputId = session.CurrentRoute?.Inputs?.FirstOrDefault()?.UID;
        var devices = new List<AudioDeviceInfo>(ports.Length);
        bool defaultAssigned = false;

        foreach (AVAudioSessionPortDescription port in ports)
        {
            if (port is null || string.IsNullOrEmpty(port.UID))
            {
                continue;
            }

            AudioDeviceKind kind = MapPortKind(port.PortType);
            int channelCount = port.Channels is { Length: > 0 } ? port.Channels.Length : 1;
            bool isDefault = !defaultAssigned && (
                string.Equals(port.UID, currentRouteInputId, StringComparison.Ordinal) ||
                string.Equals(port.PortType?.ToString(), AVAudioSession.PortBuiltInMic?.ToString(), StringComparison.Ordinal));

            if (isDefault)
            {
                defaultAssigned = true;
            }

            int defaultRate = session.SampleRate > 0 ? (int)Math.Round(session.SampleRate) : 48000;
            devices.Add(new AudioDeviceInfo(
                Id: port.UID,
                Name: port.PortName ?? port.UID,
                Kind: kind,
                DefaultSampleRate: defaultRate,
                MaxChannels: channelCount,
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

        AVAudioSession session = AVAudioSession.SharedInstance();
        AVAudioSessionPortDescription? port = session.AvailableInputs?
            .FirstOrDefault(p => string.Equals(p.UID, match.Id, StringComparison.Ordinal));

        if (port is not null)
        {
            session.SetPreferredInput(port, out _);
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

        AVAudioSession session = AVAudioSession.SharedInstance();
        ConfigureSessionCategory(session, preferredSampleRate);

        if (!session.InputAvailable)
        {
            await StopInternalAsync(AudioInputStatus.DeviceDisconnected);
            return;
        }

        IReadOnlyList<AudioDeviceInfo> devices = await GetInputDevicesAsync(cancellationToken);
        if (devices.Count == 0)
        {
            await StopInternalAsync(AudioInputStatus.DeviceDisconnected);
            return;
        }

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (Status == AudioInputStatus.Running)
            {
                return;
            }

            _preferredSampleRate = preferredSampleRate;
            EnsureRouteObserverLocked();

            if (!string.IsNullOrEmpty(_selectedDeviceId))
            {
                AVAudioSessionPortDescription? port = session.AvailableInputs?
                    .FirstOrDefault(p => string.Equals(p.UID, _selectedDeviceId, StringComparison.Ordinal));

                if (port is not null)
                {
                    session.SetPreferredInput(port, out _);
                }
            }

            AVAudioEngine engine = new();
            AVAudioInputNode inputNode = engine.InputNode;
            AVAudioFormat busFormat = inputNode.GetBusOutputFormat((nuint)0);

            if (busFormat.ChannelCount == 0 || busFormat.SampleRate <= 0)
            {
                engine.Dispose();
                SetStatusLocked(AudioInputStatus.DeviceDisconnected);
                return;
            }

            int actualSampleRate = (int)Math.Round(busFormat.SampleRate);
            int channelCount = Math.Max(1, (int)busFormat.ChannelCount);
            bool interleaved = busFormat.Interleaved;
            AVAudioCommonFormat commonFormat = busFormat.CommonFormat;

            _samplePosition = 0;
            SampleRate = actualSampleRate;
            CurrentLevel = SignalLevelMetrics.Silence;

            inputNode.InstallTapOnBus((nuint)0, (uint)TapBufferSizeFrames, busFormat, (buffer, _) =>
            {
                ProcessTapBuffer(buffer, actualSampleRate, channelCount, interleaved, commonFormat);
            });
            _tapInstalled = true;

            engine.Prepare();
            if (!engine.StartAndReturnError(out NSError? startError) || startError is not null)
            {
                try
                {
                    inputNode.RemoveTapOnBus((nuint)0);
                }
                catch
                {
                }

                _tapInstalled = false;
                engine.Dispose();
                SetStatusLocked(AudioInputStatus.Faulted);
                return;
            }

            _engine = engine;
            SetStatusLocked(AudioInputStatus.Running);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return StopInternalAsync(AudioInputStatus.Stopped);
    }

    private Task StopInternalAsync(AudioInputStatus targetStatus)
    {
        AVAudioEngine? engine;
        bool removeTap;

        lock (_sync)
        {
            engine = _engine;
            removeTap = _tapInstalled;
            _engine = null;
            _tapInstalled = false;
            CurrentLevel = SignalLevelMetrics.Silence;

            if (Status == AudioInputStatus.Running || targetStatus != AudioInputStatus.Stopped)
            {
                SetStatusLocked(targetStatus);
            }
        }

        if (engine is not null)
        {
            try
            {
                if (removeTap)
                {
                    engine.InputNode.RemoveTapOnBus((nuint)0);
                }
            }
            catch
            {
            }

            try
            {
                engine.Stop();
            }
            catch
            {
            }

            engine.Dispose();
        }

        return Task.CompletedTask;
    }

    private void ProcessTapBuffer(
        AVAudioPcmBuffer buffer,
        int sampleRate,
        int channelCount,
        bool interleaved,
        AVAudioCommonFormat commonFormat)
    {
        int frames = (int)buffer.FrameLength;
        if (frames <= 0 || commonFormat != AVAudioCommonFormat.PCMFloat32 || buffer.FloatChannelData == IntPtr.Zero)
        {
            return;
        }

        if (_captureBuffer.Length < frames)
        {
            _captureBuffer = new float[frames];
        }

        int scratchRequired = interleaved ? frames * channelCount : frames;
        if (_channelScratch.Length < scratchRequired)
        {
            _channelScratch = new float[scratchRequired];
        }

        if (channelCount == 1)
        {
            IntPtr ch0 = Marshal.ReadIntPtr(buffer.FloatChannelData, 0);
            if (ch0 == IntPtr.Zero)
            {
                return;
            }

            Marshal.Copy(ch0, _captureBuffer, 0, frames);
        }
        else if (!interleaved)
        {
            IntPtr ch0 = Marshal.ReadIntPtr(buffer.FloatChannelData, 0);
            if (ch0 == IntPtr.Zero)
            {
                return;
            }

            Marshal.Copy(ch0, _captureBuffer, 0, frames);
            for (int ch = 1; ch < channelCount; ch++)
            {
                IntPtr chPtr = Marshal.ReadIntPtr(buffer.FloatChannelData, ch * IntPtr.Size);
                if (chPtr == IntPtr.Zero)
                {
                    continue;
                }

                Marshal.Copy(chPtr, _channelScratch, 0, frames);
                for (int i = 0; i < frames; i++)
                {
                    _captureBuffer[i] += _channelScratch[i];
                }
            }

            float scale = 1f / channelCount;
            for (int i = 0; i < frames; i++)
            {
                _captureBuffer[i] *= scale;
            }
        }
        else
        {
            IntPtr ch0 = Marshal.ReadIntPtr(buffer.FloatChannelData, 0);
            if (ch0 == IntPtr.Zero)
            {
                return;
            }

            Marshal.Copy(ch0, _channelScratch, 0, frames * channelCount);
            float scale = 1f / channelCount;
            for (int i = 0; i < frames; i++)
            {
                float sum = 0f;
                int baseIndex = i * channelCount;
                for (int ch = 0; ch < channelCount; ch++)
                {
                    sum += _channelScratch[baseIndex + ch];
                }

                _captureBuffer[i] = sum * scale;
            }
        }

        ReadOnlySpan<float> span = _captureBuffer.AsSpan(0, frames);
        CurrentLevel = _levelAnalyzer.Analyze(span);

        long frameStart = _samplePosition;
        _samplePosition += frames;

        var frame = new AudioFrame(
            new ReadOnlyMemory<float>(_captureBuffer, 0, frames),
            sampleRate,
            frameStart);

        AudioFrameReceived?.Invoke(frame);
    }

    private void EnsureRouteObserverLocked()
    {
        if (_routeObserver is not null)
        {
            return;
        }

        _routeObserver = AVAudioSession.Notifications.ObserveRouteChange((_, args) =>
        {
            if (args.Reason is AVAudioSessionRouteChangeReason.OldDeviceUnavailable
                or AVAudioSessionRouteChangeReason.NoSuitableRouteForCategory)
            {
                AVAudioSession session = AVAudioSession.SharedInstance();
                bool stillAvailable = !string.IsNullOrEmpty(_selectedDeviceId) &&
                    (session.AvailableInputs?.Any(p => string.Equals(p.UID, _selectedDeviceId, StringComparison.Ordinal)) ?? false);

                if (!stillAvailable && Status == AudioInputStatus.Running)
                {
                    _ = Task.Run(() => StopInternalAsync(AudioInputStatus.DeviceDisconnected));
                }
            }
        });
    }

    private static void ConfigureSessionCategory(AVAudioSession session, int preferredSampleRate)
    {
        session.SetCategory(
            AVAudioSessionCategory.PlayAndRecord,
            AVAudioSessionCategoryOptions.DefaultToSpeaker | AVAudioSessionCategoryOptions.AllowBluetooth,
            out _);
        session.SetMode(AVAudioSessionMode.Measurement, out _);
        session.SetPreferredSampleRate(preferredSampleRate, out _);
        session.SetPreferredIOBufferDuration((double)TapBufferSizeFrames / preferredSampleRate, out _);
        session.SetActive(true, out _);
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

    private static AudioDeviceKind MapPortKind(NSString? portType)
    {
        if (portType is null)
        {
            return AudioDeviceKind.Microphone;
        }

        string value = portType.ToString();
        if (string.Equals(value, AVAudioSession.PortUsbAudio?.ToString(), StringComparison.Ordinal) ||
            string.Equals(value, AVAudioSession.PortLineIn?.ToString(), StringComparison.Ordinal) ||
            string.Equals(value, AVAudioSession.PortThunderbolt?.ToString(), StringComparison.Ordinal) ||
            string.Equals(value, AVAudioSession.PortFireWire?.ToString(), StringComparison.Ordinal))
        {
            return AudioDeviceKind.AudioInterface;
        }

        if (string.Equals(value, AVAudioSession.PortVirtual?.ToString(), StringComparison.Ordinal))
        {
            return AudioDeviceKind.Virtual;
        }

        return AudioDeviceKind.Microphone;
    }

    private void SetStatusLocked(AudioInputStatus newStatus)
    {
        if (Status == newStatus)
        {
            return;
        }

        Status = newStatus;
        StatusChanged?.Invoke(newStatus);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopInternalAsync(AudioInputStatus.Stopped);

        _routeObserver?.Dispose();
        _routeObserver = null;
    }
}
