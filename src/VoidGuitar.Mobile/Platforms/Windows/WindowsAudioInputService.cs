using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.Asio;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Mobile.Platforms.Windows;

/// <summary>
/// Windows low-latency audio capture service supporting both WASAPI (<see cref="WasapiRecorderBuilder"/>)
/// and ASIO drivers (<see cref="AsioOut"/> on a dedicated COM STA thread) for electric guitar interfaces.
/// </summary>
public sealed class WindowsAudioInputService : IAudioInputService
{
    private const int PreallocatedMonoSamples = 8192;
    private const int PreallocatedScratchBytes = PreallocatedMonoSamples * 4;
    private const int HResultAccessDenied = unchecked((int)0x80070005);
    private const int HResultDeviceInvalidated = unchecked((int)0x88890004);
    private const int HResultEndpointCreateFailed = unchecked((int)0x8889000E);
    private const int HResultNotFound = unchecked((int)0x80070490);

    private static readonly Guid IeeeFloatSubType = new("00000003-0000-0010-8000-00aa00389b71");

    private static readonly string[] AudioInterfaceKeywords =
    [
        "usb audio", "focusrite", "scarlett", "steinberg", "behringer", "presonus",
        "motu", "audient", "universal audio", "rme ", "roland", "yamaha", "asio",
        "line in", "line-in", "instrument", "guitar", "interface", "mixer", "audio codec", "studio"
    ];

    private static readonly string[] VirtualDeviceKeywords =
    [
        "virtual", "vb-audio", "voicemeeter", "cable", "loopback", "obs",
        "nvidia broadcast", "steam streaming"
    ];

    private readonly SignalLevelAnalyzer _levelAnalyzer = new();
    private readonly Lock _sync = new();
    private readonly AsioStaDispatcher _asioSta;
    private readonly bool _ownsAsioSta;

    private MMDeviceEnumerator? _enumerator;
    private MMDeviceNotificationClient? _notificationClient;
    private MMDevice? _activeDevice;
    private WasapiRecorder? _recorder;
    private WaveFormat? _captureFormat;

    private AsioOut? _asioOut;
    private string? _activeAsioDriverName;
    private int? _asioSelectedChannel;
    private int _asioRecordChannels;
    private int _asioDriverInputChannels;
    private byte[] _asioScratchBytes = new byte[PreallocatedScratchBytes];

    private float[] _monoBuffer = new float[PreallocatedMonoSamples];
    private string? _selectedDeviceId;
    private int _preferredSampleRate = 48000;
    private long _samplePosition;
    private bool _disposed;

    public WindowsAudioInputService(AsioStaDispatcher? asioSta = null)
    {
        if (asioSta is null)
        {
            _asioSta = new AsioStaDispatcher();
            _ownsAsioSta = true;
        }
        else
        {
            _asioSta = asioSta;
            _ownsAsioSta = false;
        }
    }

    public AudioDeviceInfo? SelectedDevice { get; private set; }
    public AudioInputStatus Status { get; private set; } = AudioInputStatus.Stopped;
    public SignalLevelMetrics CurrentLevel { get; private set; } = SignalLevelMetrics.Silence;
    public int SampleRate { get; private set; } = 48000;

    public event Action<AudioFrame>? AudioFrameReceived;
    public event Action<AudioInputStatus>? StatusChanged;

    internal string? ActiveOrSelectedAsioDriverName
    {
        get
        {
            lock (_sync)
            {
                if (!string.IsNullOrWhiteSpace(_activeAsioDriverName))
                {
                    return _activeAsioDriverName;
                }

                if (TryParseAsioDeviceId(_selectedDeviceId, out string driver, out _))
                {
                    return driver;
                }

                return null;
            }
        }
    }

    internal bool TryShowActiveAsioControlPanel(string driverName)
    {
        lock (_sync)
        {
            if (_asioOut is null ||
                !string.Equals(_activeAsioDriverName, driverName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            AsioOut active = _asioOut;
            return _asioSta.Invoke(() =>
            {
                active.ShowControlPanel();
                return true;
            });
        }
    }

    internal static bool TryParseAsioDeviceId(string? deviceId, out string driverName, out int? channelIndex)
    {
        driverName = string.Empty;
        channelIndex = null;

        if (string.IsNullOrWhiteSpace(deviceId) ||
            !deviceId.StartsWith("asio::", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string rest = deviceId["asio::".Length..];
        int mixIdx = rest.LastIndexOf("::mix", StringComparison.OrdinalIgnoreCase);
        if (mixIdx > 0 && mixIdx + 5 == rest.Length)
        {
            driverName = rest[..mixIdx];
            channelIndex = null;
            return !string.IsNullOrWhiteSpace(driverName);
        }

        int chIdx = rest.LastIndexOf("::ch::", StringComparison.OrdinalIgnoreCase);
        if (chIdx > 0 && int.TryParse(rest[(chIdx + 6)..], out int parsedChannel) && parsedChannel >= 0)
        {
            driverName = rest[..chIdx];
            channelIndex = parsedChannel;
            return !string.IsNullOrWhiteSpace(driverName);
        }

        return false;
    }

    public Task<IReadOnlyList<AudioDeviceInfo>> GetInputDevicesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<AudioDeviceInfo> devices = [];

        try
        {
            MMDeviceEnumerator enumerator = EnsureEnumerator();
            string? defaultId = null;

            if (enumerator.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia, out MMDevice? defaultDevice) &&
                defaultDevice is not null)
            {
                using (defaultDevice)
                {
                    defaultId = defaultDevice.ID;
                }
            }

            using MMDeviceCollection collection = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
            foreach (MMDevice dev in collection)
            {
                using (dev)
                {
                    int rate = 48000;
                    int channels = 1;
                    try
                    {
                        using AudioClient audioClient = dev.CreateAudioClient();
                        WaveFormat mix = audioClient.MixFormat;
                        if (mix is not null)
                        {
                            rate = mix.SampleRate > 0 ? mix.SampleRate : 48000;
                            channels = Math.Max(1, mix.Channels);
                        }
                    }
                    catch
                    {
                    }

                    string friendlyName = string.IsNullOrWhiteSpace(dev.FriendlyName)
                        ? (dev.DeviceFriendlyName ?? dev.ID)
                        : dev.FriendlyName;

                    devices.Add(new AudioDeviceInfo(
                        Id: dev.ID,
                        Name: friendlyName,
                        Kind: ClassifyDeviceKind(friendlyName),
                        DefaultSampleRate: rate,
                        MaxChannels: channels,
                        IsDefault: string.Equals(dev.ID, defaultId, StringComparison.OrdinalIgnoreCase)));
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (COMException)
        {
        }

        AppendAsioDevices(devices);

        if (devices.Count > 0 && !devices.Any(d => d.IsDefault))
        {
            devices[0] = devices[0] with { IsDefault = true };
        }

        lock (_sync)
        {
            if (SelectedDevice is null || !devices.Any(d => string.Equals(d.Id, SelectedDevice.Id, StringComparison.OrdinalIgnoreCase)))
            {
                SelectedDevice = devices.FirstOrDefault(d => d.IsDefault) ?? devices.FirstOrDefault();
                _selectedDeviceId = SelectedDevice?.Id;
            }
        }

        return Task.FromResult<IReadOnlyList<AudioDeviceInfo>>(devices);
    }

    private void AppendAsioDevices(List<AudioDeviceInfo> devices)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            string? activeDriver;
            int activeChannels;
            lock (_sync)
            {
                activeDriver = _activeAsioDriverName;
                activeChannels = _asioDriverInputChannels;
            }

            IReadOnlyList<(string DriverName, int InputChannels)> drivers = _asioSta.Invoke(() =>
            {
                string[] names = AsioOut.GetDriverNames();
                var list = new List<(string, int)>(names.Length);

                foreach (string driver in names)
                {
                    if (string.IsNullOrWhiteSpace(driver))
                    {
                        continue;
                    }

                    int chCount = 2;
                    if (string.Equals(driver, activeDriver, StringComparison.OrdinalIgnoreCase) && activeChannels > 0)
                    {
                        chCount = activeChannels;
                    }
                    else
                    {
                        try
                        {
                            using var probe = new AsioOut(driver);
                            if (probe.DriverInputChannelCount > 0)
                            {
                                chCount = probe.DriverInputChannelCount;
                            }
                        }
                        catch
                        {
                            // Driver registered in Windows but hardware may be unplugged; expose fallback Ch 1 & Ch 2.
                            chCount = 2;
                        }
                    }

                    list.Add((driver, Math.Clamp(chCount, 1, 32)));
                }

                return (IReadOnlyList<(string, int)>)list;
            });

            foreach ((string driver, int chCount) in drivers)
            {
                for (int c = 0; c < chCount; c++)
                {
                    string label = c == 0
                        ? $"ASIO: {driver} — Вход 1 (Гитарный)"
                        : $"ASIO: {driver} — Вход {c + 1}";

                    devices.Add(new AudioDeviceInfo(
                        Id: $"asio::{driver}::ch::{c}",
                        Name: label,
                        Kind: AudioDeviceKind.Asio,
                        DefaultSampleRate: 48000,
                        MaxChannels: 1,
                        IsDefault: false));
                }

                devices.Add(new AudioDeviceInfo(
                    Id: $"asio::{driver}::mix",
                    Name: $"ASIO: {driver} — Моно микс",
                    Kind: AudioDeviceKind.Asio,
                    DefaultSampleRate: 48000,
                    MaxChannels: chCount,
                    IsDefault: false));
            }
        }
        catch
        {
        }
    }

    public async Task<bool> SelectDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        IReadOnlyList<AudioDeviceInfo> devices = await GetInputDevicesAsync(cancellationToken);
        AudioDeviceInfo? match = devices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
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

            if (TryParseAsioDeviceId(_selectedDeviceId, out string asioDriver, out int? asioChannel))
            {
                StartAsioCaptureLocked(asioDriver, asioChannel, preferredSampleRate);
                return;
            }

            MMDeviceEnumerator enumerator = EnsureEnumerator();
            EnsureNotificationClientLocked(enumerator);

            MMDevice? device = null;
            WasapiRecorder? recorder = null;

            try
            {
                device = ResolveTargetDevice(enumerator, _selectedDeviceId);
                if (device is null)
                {
                    SetStatusLocked(AudioInputStatus.DeviceDisconnected);
                    return;
                }

                recorder = StartRecorderWithFallback(device, preferredSampleRate);
                _activeDevice = device;
                _recorder = recorder;
                SetStatusLocked(AudioInputStatus.Running);
            }
            catch (Exception ex)
            {
                CleanupRecorder(recorder, device);
                _recorder = null;
                _activeDevice = null;
                _captureFormat = null;
                SetStatusLocked(ClassifyExceptionStatus(ex));
            }
        }
    }

    private void StartAsioCaptureLocked(string driverName, int? channelIndex, int preferredSampleRate)
    {
        AsioOut? asio = null;
        try
        {
            (AsioOut Created, int DriverInputChannels, int RecordChannels, int ActualSampleRate) started = _asioSta.Invoke(() =>
            {
                var instance = new AsioOut(driverName);
                try
                {
                    int driverInputs = Math.Max(1, instance.DriverInputChannelCount);
                    if (channelIndex is int ch && ch >= driverInputs)
                    {
                        throw new InvalidOperationException(
                            $"ASIO channel {ch + 1} is out of range for driver '{driverName}' ({driverInputs} inputs).");
                    }

                    int recordChannels = channelIndex is int selected
                        ? Math.Min(driverInputs, Math.Max(selected + 1, Math.Min(2, driverInputs)))
                        : driverInputs;

                    instance.InputChannelOffset = 0;

                    int actualRate = preferredSampleRate;
#pragma warning disable CS0618 // AsioOut.InitRecordAndPlayback used for record-only ASIO capture
                    try
                    {
                        instance.InitRecordAndPlayback(null, recordChannels, preferredSampleRate);
                    }
                    catch when (preferredSampleRate != 48000)
                    {
                        actualRate = 48000;
                        instance.InitRecordAndPlayback(null, recordChannels, actualRate);
                    }

                    instance.AudioAvailable += OnAsioAudioAvailable;
                    instance.PlaybackStopped += OnAsioPlaybackStopped;
                    instance.Play();

                    return (instance, driverInputs, recordChannels, actualRate);
                }
                catch
                {
                    instance.AudioAvailable -= OnAsioAudioAvailable;
#pragma warning restore CS0618
                    instance.PlaybackStopped -= OnAsioPlaybackStopped;
                    try { instance.Dispose(); } catch { }
                    throw;
                }
            });

            asio = started.Created;
            _asioOut = asio;
            _activeAsioDriverName = driverName;
            _asioSelectedChannel = channelIndex;
            _asioRecordChannels = started.RecordChannels;
            _asioDriverInputChannels = started.DriverInputChannels;
            SampleRate = started.ActualSampleRate;
            _samplePosition = 0;
            CurrentLevel = SignalLevelMetrics.Silence;

            if (_monoBuffer.Length < PreallocatedMonoSamples)
            {
                _monoBuffer = new float[PreallocatedMonoSamples];
            }

            if (_asioScratchBytes.Length < PreallocatedScratchBytes)
            {
                _asioScratchBytes = new byte[PreallocatedScratchBytes];
            }

            SetStatusLocked(AudioInputStatus.Running);
        }
        catch (Exception ex)
        {
            CleanupAsio(asio);
            _asioOut = null;
            _activeAsioDriverName = null;
            _asioSelectedChannel = null;
            _asioRecordChannels = 0;
            _asioDriverInputChannels = 0;
            SetStatusLocked(ClassifyAsioExceptionStatus(ex));
        }
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return StopInternalAsync(AudioInputStatus.Stopped);
    }

    private Task StopInternalAsync(AudioInputStatus targetStatus)
    {
        WasapiRecorder? recorder;
        MMDevice? device;
        AsioOut? asio;

        lock (_sync)
        {
            recorder = _recorder;
            device = _activeDevice;
            _recorder = null;
            _activeDevice = null;
            _captureFormat = null;

            asio = _asioOut;
            _asioOut = null;
            _activeAsioDriverName = null;
            _asioSelectedChannel = null;
            _asioRecordChannels = 0;
            _asioDriverInputChannels = 0;

            CurrentLevel = SignalLevelMetrics.Silence;

            if (Status == AudioInputStatus.Running || targetStatus != AudioInputStatus.Stopped)
            {
                SetStatusLocked(targetStatus);
            }
        }

        CleanupRecorder(recorder, device);
        CleanupAsio(asio);
        return Task.CompletedTask;
    }

#pragma warning disable CS0618 // AsioOut.InitRecordAndPlayback + AsioAudioAvailableEventArgs used for record-only ASIO capture
    private void OnAsioAudioAvailable(object? sender, AsioAudioAvailableEventArgs e)
#pragma warning restore CS0618
    {
        int sampleCount = e.SamplesPerBuffer;
        if (sampleCount <= 0)
        {
            return;
        }

        if (!TryMapAsioSampleFormat(e.AsioSampleType, out AsioSampleFormat format))
        {
            return;
        }

        int bytesPerSample = AsioChannelExtractor.GetBytesPerSample(format);
        int byteCount = sampleCount * bytesPerSample;

        if (_monoBuffer.Length < sampleCount)
        {
            _monoBuffer = new float[sampleCount];
        }

        if (_asioScratchBytes.Length < byteCount)
        {
            _asioScratchBytes = new byte[byteCount];
        }

        Span<float> dest = _monoBuffer.AsSpan(0, sampleCount);
        IntPtr[] inputBuffers = e.InputBuffers;
        int? selectedChannel = _asioSelectedChannel;

        if (selectedChannel is int ch)
        {
            if (ch >= 0 && ch < inputBuffers.Length && inputBuffers[ch] != IntPtr.Zero)
            {
                Marshal.Copy(inputBuffers[ch], _asioScratchBytes, 0, byteCount);
                AsioChannelExtractor.ExtractPlanarChannel(
                    _asioScratchBytes.AsSpan(0, byteCount),
                    sampleCount,
                    format,
                    dest);
            }
            else
            {
                dest.Clear();
            }
        }
        else
        {
            dest.Clear();
            int maxChannels = Math.Min(inputBuffers.Length, Math.Max(1, _asioRecordChannels));
            int validChannels = 0;

            for (int c = 0; c < maxChannels; c++)
            {
                IntPtr ptr = inputBuffers[c];
                if (ptr == IntPtr.Zero)
                {
                    continue;
                }

                Marshal.Copy(ptr, _asioScratchBytes, 0, byteCount);
                AsioChannelExtractor.AccumulatePlanarChannel(
                    _asioScratchBytes.AsSpan(0, byteCount),
                    sampleCount,
                    format,
                    dest);
                validChannels++;
            }

            if (validChannels > 1)
            {
                AsioChannelExtractor.ScaleInPlace(dest, 1f / validChannels);
            }
        }

        CurrentLevel = _levelAnalyzer.Analyze(dest);
        long frameStart = _samplePosition;
        _samplePosition += sampleCount;

        var frame = new AudioFrame(
            new ReadOnlyMemory<float>(_monoBuffer, 0, sampleCount),
            SampleRate,
            frameStart);

        AudioFrameReceived?.Invoke(frame);
    }

    private void OnAsioPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is null)
        {
            return;
        }

        AudioInputStatus status = ClassifyAsioExceptionStatus(e.Exception);
        _ = Task.Run(() => StopInternalAsync(status));
    }

    private static bool TryMapAsioSampleFormat(AsioSampleType sampleType, out AsioSampleFormat format)
    {
        switch (sampleType)
        {
            case AsioSampleType.Int32LSB:
                format = AsioSampleFormat.Int32LSB;
                return true;
            case AsioSampleType.Float32LSB:
                format = AsioSampleFormat.Float32LSB;
                return true;
            case AsioSampleType.Int24LSB:
                format = AsioSampleFormat.Int24LSB;
                return true;
            case AsioSampleType.Int16LSB:
                format = AsioSampleFormat.Int16LSB;
                return true;
            default:
                format = default;
                return false;
        }
    }

    private void CleanupAsio(AsioOut? asio)
    {
        if (asio is null)
        {
            return;
        }

        try
        {
            _asioSta.Invoke(() =>
            {
#pragma warning disable CS0618
                asio.AudioAvailable -= OnAsioAudioAvailable;
#pragma warning restore CS0618
                asio.PlaybackStopped -= OnAsioPlaybackStopped;

                try
                {
                    asio.Stop();
                }
                catch
                {
                }

                try
                {
                    asio.Dispose();
                }
                catch
                {
                }
            });
        }
        catch
        {
        }
    }

    private void OnRecorderDataAvailable(
        ReadOnlySpan<byte> data,
        AudioClientBufferFlags flags,
        long devicePosition,
        long qpcPosition)
    {
        WaveFormat? format = _captureFormat;
        if (format is null || data.IsEmpty)
        {
            return;
        }

        int channels = Math.Max(1, format.Channels);
        int bytesPerSample = Math.Max(1, format.BitsPerSample / 8);
        int blockAlign = format.BlockAlign > 0 ? format.BlockAlign : bytesPerSample * channels;
        int frameCount = data.Length / blockAlign;

        if (frameCount <= 0)
        {
            return;
        }

        if (_monoBuffer.Length < frameCount)
        {
            _monoBuffer = new float[frameCount];
        }

        Span<float> dest = _monoBuffer.AsSpan(0, frameCount);

        if ((flags & AudioClientBufferFlags.Silent) != 0)
        {
            dest.Clear();
        }
        else
        {
            ConvertToMonoFloat(data, format, channels, frameCount, dest);
        }

        CurrentLevel = _levelAnalyzer.Analyze(dest);
        long frameStart = _samplePosition;
        _samplePosition += frameCount;

        var frame = new AudioFrame(
            new ReadOnlyMemory<float>(_monoBuffer, 0, frameCount),
            format.SampleRate > 0 ? format.SampleRate : SampleRate,
            frameStart);

        AudioFrameReceived?.Invoke(frame);
    }

    private void OnRecorderStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is null)
        {
            return;
        }

        AudioInputStatus status = ClassifyExceptionStatus(e.Exception);
        _ = Task.Run(() => StopInternalAsync(status));
    }

    private static void ConvertToMonoFloat(
        ReadOnlySpan<byte> data,
        WaveFormat format,
        int channels,
        int frameCount,
        Span<float> destination)
    {
        bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (format is WaveFormatExtensible extensible && extensible.SubFormat == IeeeFloatSubType);

        if (isFloat && format.BitsPerSample == 32)
        {
            ReadOnlySpan<float> floats = MemoryMarshal.Cast<byte, float>(data);
            if (channels == 1)
            {
                floats.Slice(0, frameCount).CopyTo(destination);
                return;
            }

            float invChannels = 1f / channels;
            for (int f = 0; f < frameCount; f++)
            {
                int baseIdx = f * channels;
                float sum = 0f;
                for (int c = 0; c < channels; c++)
                {
                    sum += floats[baseIdx + c];
                }

                destination[f] = sum * invChannels;
            }

            return;
        }

        if (format.BitsPerSample == 16)
        {
            const float scale16 = 1f / 32768f;
            float invChannels = scale16 / channels;
            int stride = channels * 2;

            for (int f = 0; f < frameCount; f++)
            {
                int offset = f * stride;
                float sum = 0f;
                for (int c = 0; c < channels; c++)
                {
                    sum += BinaryPrimitives.ReadInt16LittleEndian(data.Slice(offset + c * 2, 2));
                }

                destination[f] = sum * invChannels;
            }

            return;
        }

        if (format.BitsPerSample == 24)
        {
            const float scale24 = 1f / 8388608f;
            float invChannels = scale24 / channels;
            int stride = channels * 3;

            for (int f = 0; f < frameCount; f++)
            {
                int offset = f * stride;
                float sum = 0f;
                for (int c = 0; c < channels; c++)
                {
                    int idx = offset + c * 3;
                    int sample = data[idx] | (data[idx + 1] << 8) | ((sbyte)data[idx + 2] << 16);
                    sum += sample;
                }

                destination[f] = sum * invChannels;
            }

            return;
        }

        if (format.BitsPerSample == 32)
        {
            const float scale32 = 1f / 2147483648f;
            float invChannels = scale32 / channels;
            int stride = channels * 4;

            for (int f = 0; f < frameCount; f++)
            {
                int offset = f * stride;
                float sum = 0f;
                for (int c = 0; c < channels; c++)
                {
                    sum += BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset + c * 4, 4));
                }

                destination[f] = sum * invChannels;
            }

            return;
        }

        destination.Clear();
    }

    private WasapiRecorder StartRecorderWithFallback(MMDevice device, int preferredSampleRate)
    {
        WasapiRecorder? candidate = null;
        try
        {
            candidate = new WasapiRecorderBuilder()
                .WithDevice(device)
                .WithSharedMode()
                .WithRawMode()
                .WithLowLatency(true)
                .WithEventSync()
                .WithMmcssThreadPriority("Pro Audio")
                .Build();

            ConfigureAndStartRecorder(candidate, preferredSampleRate);
            return candidate;
        }
        catch (Exception ex) when (ClassifyExceptionStatus(ex) is not AudioInputStatus.PermissionDenied
            and not AudioInputStatus.DeviceDisconnected)
        {
            CleanupRecorder(candidate, device: null);

            WasapiRecorder fallback = new WasapiRecorderBuilder()
                .WithDevice(device)
                .WithSharedMode()
                .WithEventSync()
                .Build();

            try
            {
                ConfigureAndStartRecorder(fallback, preferredSampleRate);
                return fallback;
            }
            catch
            {
                CleanupRecorder(fallback, device: null);
                throw;
            }
        }
    }

    private void ConfigureAndStartRecorder(WasapiRecorder recorder, int preferredSampleRate)
    {
        _captureFormat = recorder.WaveFormat;
        SampleRate = _captureFormat.SampleRate > 0 ? _captureFormat.SampleRate : preferredSampleRate;
        _samplePosition = 0;
        CurrentLevel = SignalLevelMetrics.Silence;

        if (_monoBuffer.Length < PreallocatedMonoSamples)
        {
            _monoBuffer = new float[PreallocatedMonoSamples];
        }

        recorder.DataAvailable += OnRecorderDataAvailable;
        recorder.RecordingStopped += OnRecorderStopped;
        recorder.StartRecording();
    }

    private static MMDevice? ResolveTargetDevice(MMDeviceEnumerator enumerator, string? preferredId)
    {
        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            try
            {
                MMDevice candidate = enumerator.GetDevice(preferredId);
                if (candidate.State == DeviceState.Active && candidate.DataFlow == DataFlow.Capture)
                {
                    return candidate;
                }

                candidate.Dispose();
            }
            catch (Exception ex) when (ClassifyExceptionStatus(ex) != AudioInputStatus.PermissionDenied)
            {
            }
        }

        return enumerator.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia, out MMDevice? defaultDevice)
            ? defaultDevice
            : null;
    }

    private void CleanupRecorder(WasapiRecorder? recorder, MMDevice? device)
    {
        if (recorder is not null)
        {
            recorder.DataAvailable -= OnRecorderDataAvailable;
            recorder.RecordingStopped -= OnRecorderStopped;

            try
            {
                if (recorder.CaptureState is CaptureState.Capturing or CaptureState.Starting)
                {
                    recorder.StopRecording();
                }
            }
            catch
            {
            }

            try
            {
                recorder.Dispose();
            }
            catch
            {
            }
        }

        try
        {
            device?.Dispose();
        }
        catch
        {
        }
    }

    private MMDeviceEnumerator EnsureEnumerator()
    {
        return _enumerator ??= new MMDeviceEnumerator();
    }

    private void EnsureNotificationClientLocked(MMDeviceEnumerator enumerator)
    {
        if (_notificationClient is not null)
        {
            return;
        }

        _notificationClient = enumerator.CreateNotificationClient(useSynchronizationContext: false);
        _notificationClient.DeviceRemoved += OnDeviceRemoved;
        _notificationClient.DeviceStateChanged += OnDeviceStateChanged;
    }

    private void OnDeviceRemoved(object? sender, DeviceNotificationEventArgs e)
    {
        HandlePotentialDisconnect(e.DeviceId);
    }

    private void OnDeviceStateChanged(object? sender, DeviceStateChangedEventArgs e)
    {
        if (e.NewState != DeviceState.Active)
        {
            HandlePotentialDisconnect(e.DeviceId);
        }
    }

    private void HandlePotentialDisconnect(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return;
        }

        bool matchesActive;
        lock (_sync)
        {
            matchesActive = Status == AudioInputStatus.Running &&
                string.Equals(_activeDevice?.ID ?? _selectedDeviceId, deviceId, StringComparison.OrdinalIgnoreCase);
        }

        if (matchesActive)
        {
            _ = Task.Run(() => StopInternalAsync(AudioInputStatus.DeviceDisconnected));
        }
    }

    private static AudioInputStatus ClassifyAsioExceptionStatus(Exception ex)
    {
        if (ex is COMException or InvalidOperationException)
        {
            return AudioInputStatus.DeviceDisconnected;
        }

        return ClassifyExceptionStatus(ex);
    }

    private static AudioInputStatus ClassifyExceptionStatus(Exception ex)
    {
        if (ex is UnauthorizedAccessException)
        {
            return AudioInputStatus.PermissionDenied;
        }

        if (ex is COMException comEx)
        {
            return comEx.HResult switch
            {
                HResultAccessDenied => AudioInputStatus.PermissionDenied,
                HResultDeviceInvalidated or HResultEndpointCreateFailed or HResultNotFound => AudioInputStatus.DeviceDisconnected,
                _ => AudioInputStatus.Faulted
            };
        }

        return AudioInputStatus.Faulted;
    }

    private static AudioDeviceKind ClassifyDeviceKind(string deviceName)
    {
        string lower = deviceName.ToLowerInvariant();
        foreach (string kw in VirtualDeviceKeywords)
        {
            if (lower.Contains(kw, StringComparison.Ordinal))
            {
                return AudioDeviceKind.Virtual;
            }
        }

        foreach (string kw in AudioInterfaceKeywords)
        {
            if (lower.Contains(kw, StringComparison.Ordinal))
            {
                return AudioDeviceKind.AudioInterface;
            }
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

        if (_notificationClient is not null)
        {
            _notificationClient.DeviceRemoved -= OnDeviceRemoved;
            _notificationClient.DeviceStateChanged -= OnDeviceStateChanged;
            _notificationClient.Dispose();
            _notificationClient = null;
        }

        _enumerator?.Dispose();
        _enumerator = null;

        if (_ownsAsioSta)
        {
            _asioSta.Dispose();
        }
    }
}
