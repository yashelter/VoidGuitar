using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Mobile.Services;

/// <summary>
/// Cross-platform <see cref="IAudioInputService"/> that routes audio capture either to the
/// native platform backend (Android/iOS/Windows) or to <see cref="SimulatedAudioInputService"/>
/// when the user chooses simulated / no-microphone mode.
/// </summary>
public sealed class HybridAudioInputService : IAudioInputService
{
    private readonly IAudioInputService _native;
    private readonly SimulatedAudioInputService _simulated;
    private readonly SemaphoreSlim _transition = new(1, 1);

    private IAudioInputService _active;
    private int _preferredSampleRate = 48000;
    private bool _disposed;

    public HybridAudioInputService(
        IAudioInputService nativeInputService,
        SimulatedAudioInputService simulatedInputService)
    {
        _native = nativeInputService ?? throw new ArgumentNullException(nameof(nativeInputService));
        _simulated = simulatedInputService ?? throw new ArgumentNullException(nameof(simulatedInputService));

        _active = ReferenceEquals(_native, _simulated) ? _simulated : _native;

        _native.AudioFrameReceived += OnNativeFrameReceived;
        _native.StatusChanged += OnNativeStatusChanged;

        if (!ReferenceEquals(_native, _simulated))
        {
            _simulated.AudioFrameReceived += OnSimulatedFrameReceived;
            _simulated.StatusChanged += OnSimulatedStatusChanged;
        }
    }

    public bool IsSimulatedMode => ReferenceEquals(_active, _simulated);
    public SimulatedAudioInputService SimulatedInput => _simulated;

    public AudioDeviceInfo? SelectedDevice => Volatile.Read(ref _active).SelectedDevice;
    public AudioInputStatus Status => Volatile.Read(ref _active).Status;
    public SignalLevelMetrics CurrentLevel => Volatile.Read(ref _active).CurrentLevel;
    public int SampleRate => Volatile.Read(ref _active).SampleRate;

    public event Action<AudioFrame>? AudioFrameReceived;
    public event Action<AudioInputStatus>? StatusChanged;

    public async Task<IReadOnlyList<AudioDeviceInfo>> GetInputDevicesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<AudioDeviceInfo> combined = [];
        if (!ReferenceEquals(_native, _simulated))
        {
            try
            {
                IReadOnlyList<AudioDeviceInfo> nativeDevices = await _native.GetInputDevicesAsync(cancellationToken);
                combined.AddRange(nativeDevices);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
        }

        IReadOnlyList<AudioDeviceInfo> simulatedDevices = await _simulated.GetInputDevicesAsync(cancellationToken);
        bool hasNativeDefault = combined.Any(d => d.IsDefault);
        foreach (AudioDeviceInfo simDevice in simulatedDevices)
        {
            combined.Add(hasNativeDefault
                ? simDevice with { IsDefault = false }
                : simDevice);
        }

        return combined;
    }

    public async Task<bool> SelectDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        await _transition.WaitAsync(cancellationToken);
        IAudioInputService previous = _active;
        AudioInputStatus before = previous.Status;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                return false;
            }

            IReadOnlyList<AudioDeviceInfo> simulatedDevices = await _simulated.GetInputDevicesAsync(cancellationToken);
            bool isSimulatedTarget = simulatedDevices.Any(d => string.Equals(d.Id, deviceId, StringComparison.Ordinal));

            if (isSimulatedTarget)
            {
                bool selected = await _simulated.SelectDeviceAsync(deviceId, cancellationToken);
                if (!selected)
                {
                    return false;
                }

                await SwitchActiveServiceAsync(_simulated, cancellationToken);
                return true;
            }

            if (ReferenceEquals(_native, _simulated))
            {
                return false;
            }

            bool nativeSelected = await _native.SelectDeviceAsync(deviceId, cancellationToken);
            if (!nativeSelected)
            {
                return false;
            }

            await SwitchActiveServiceAsync(_native, cancellationToken);
            return true;
        }
        finally
        {
            EndTransition(previous, before);
        }
    }

    /// <summary>
    /// Explicitly toggles between native hardware audio capture and <see cref="SimulatedAudioInputService"/>.
    /// </summary>
    public async Task SetSimulatedModeAsync(bool useSimulated, CancellationToken cancellationToken = default)
    {
        await _transition.WaitAsync(cancellationToken);
        IAudioInputService previous = _active;
        AudioInputStatus before = previous.Status;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            IAudioInputService target = useSimulated || ReferenceEquals(_native, _simulated)
                ? _simulated
                : _native;

            await SwitchActiveServiceAsync(target, cancellationToken);
        }
        finally
        {
            EndTransition(previous, before);
        }
    }

    /// <summary>
    /// Applies persisted device audio source preferences (manual/simulated mode or preferred hardware input).
    /// </summary>
    public async Task ApplyDeviceSettingsAsync(
        AudioSourceMode inputMode,
        string? preferredInputDeviceId,
        CancellationToken cancellationToken = default)
    {
        if (inputMode == AudioSourceMode.ManualOnly)
        {
            await SetSimulatedModeAsync(true, cancellationToken);
            return;
        }

        if (!string.IsNullOrWhiteSpace(preferredInputDeviceId))
        {
            try
            {
                if (await SelectDeviceAsync(preferredInputDeviceId, cancellationToken))
                {
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Fall back to default native input if preferred device is unavailable.
            }
        }

        await SetSimulatedModeAsync(false, cancellationToken);
    }

    public async Task StartAsync(int preferredSampleRate = 48000, CancellationToken cancellationToken = default)
    {
        await _transition.WaitAsync(cancellationToken);
        IAudioInputService previous = _active;
        AudioInputStatus before = previous.Status;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _preferredSampleRate = preferredSampleRate;
            await Volatile.Read(ref _active).StartAsync(preferredSampleRate, cancellationToken);
        }
        finally
        {
            EndTransition(previous, before);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _transition.WaitAsync(cancellationToken);
        IAudioInputService previous = _active;
        AudioInputStatus before = previous.Status;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await Volatile.Read(ref _active).StopAsync(cancellationToken);
        }
        finally
        {
            EndTransition(previous, before);
        }
    }

    private async Task SwitchActiveServiceAsync(IAudioInputService target, CancellationToken cancellationToken)
    {
        IAudioInputService previous = _active;
        if (ReferenceEquals(previous, target))
        {
            return;
        }

        bool wasRunning = previous.Status == AudioInputStatus.Running;
        if (wasRunning)
        {
            await previous.StopAsync(cancellationToken);
        }

        Volatile.Write(ref _active, target);
        if (wasRunning)
        {
            await target.StartAsync(_preferredSampleRate, cancellationToken);
        }
    }

    private void EndTransition(IAudioInputService previous, AudioInputStatus before)
    {
        IAudioInputService current = _active;
        AudioInputStatus after = current.Status;
        _transition.Release();
        if (!ReferenceEquals(previous, current) || before != after)
        {
            StatusChanged?.Invoke(after);
        }
    }

    private void OnNativeFrameReceived(AudioFrame frame)
    {
        if (ReferenceEquals(Volatile.Read(ref _active), _native))
        {
            AudioFrameReceived?.Invoke(frame);
        }
    }

    private void OnSimulatedFrameReceived(AudioFrame frame)
    {
        if (ReferenceEquals(Volatile.Read(ref _active), _simulated))
        {
            AudioFrameReceived?.Invoke(frame);
        }
    }

    private void OnNativeStatusChanged(AudioInputStatus status)
    {
        if (_transition.CurrentCount != 0 && ReferenceEquals(Volatile.Read(ref _active), _native))
        {
            StatusChanged?.Invoke(status);
        }
    }

    private void OnSimulatedStatusChanged(AudioInputStatus status)
    {
        if (_transition.CurrentCount != 0 && ReferenceEquals(Volatile.Read(ref _active), _simulated))
        {
            StatusChanged?.Invoke(status);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _transition.WaitAsync();
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }
        finally
        {
            _transition.Release();
        }

        _native.AudioFrameReceived -= OnNativeFrameReceived;
        _native.StatusChanged -= OnNativeStatusChanged;

        if (!ReferenceEquals(_native, _simulated))
        {
            _simulated.AudioFrameReceived -= OnSimulatedFrameReceived;
            _simulated.StatusChanged -= OnSimulatedStatusChanged;
            await _native.DisposeAsync();
        }

        await _simulated.DisposeAsync();
    }
}
