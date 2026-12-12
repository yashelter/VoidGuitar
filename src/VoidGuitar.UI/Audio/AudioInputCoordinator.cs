using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.UI.Audio;

internal sealed class AudioInputCoordinator(IAudioInputService? device = null)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<Channel> _owners = [];
    private volatile Channel? _active;

    public IAudioInputService? CreateChannel(bool tuner = false) =>
        device is null ? null : new Channel(this, device, tuner);

    private async Task StartAsync(Channel channel, int sampleRate, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (device!.Status != AudioInputStatus.Running)
            {
                await device.StartAsync(sampleRate, cancellationToken);
            }

            _owners.Remove(channel);
            _owners.Add(channel);
            _active = _owners.LastOrDefault(owner => owner.IsTuner) ?? channel;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StopAsync(Channel channel, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_owners.Remove(channel))
            {
                return;
            }

            _active = _owners.LastOrDefault(owner => owner.IsTuner) ?? _owners.LastOrDefault();
            if (_active is null)
            {
                await device!.StopAsync(cancellationToken);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed class Channel(AudioInputCoordinator coordinator, IAudioInputService input, bool tuner) : IAudioInputService
    {
        public bool IsTuner => tuner;
        public AudioDeviceInfo? SelectedDevice => input.SelectedDevice;
        public AudioInputStatus Status => coordinator._active == this ? input.Status : AudioInputStatus.Stopped;
        public SignalLevelMetrics CurrentLevel => input.CurrentLevel;
        public int SampleRate => input.SampleRate;
        public event Action<AudioFrame>? AudioFrameReceived;
        public event Action<AudioInputStatus>? StatusChanged
        {
            add => input.StatusChanged += value;
            remove => input.StatusChanged -= value;
        }

        public Task<IReadOnlyList<AudioDeviceInfo>> GetInputDevicesAsync(CancellationToken cancellationToken = default) =>
            input.GetInputDevicesAsync(cancellationToken);

        public Task<bool> SelectDeviceAsync(string deviceId, CancellationToken cancellationToken = default) =>
            coordinator._active is not null && coordinator._active != this
                ? Task.FromResult(SelectedDevice?.Id == deviceId)
                : input.SelectDeviceAsync(deviceId, cancellationToken);

        public async Task StartAsync(int preferredSampleRate = 48000, CancellationToken cancellationToken = default)
        {
            await coordinator.StartAsync(this, preferredSampleRate, cancellationToken);
            input.AudioFrameReceived -= ForwardFrame;
            input.AudioFrameReceived += ForwardFrame;
        }

        private void ForwardFrame(AudioFrame frame)
        {
            if (coordinator._active == this)
            {
                AudioFrameReceived?.Invoke(frame);
            }
        }

        public async Task StopAsync(CancellationToken cancellationToken = default)
        {
            await coordinator.StopAsync(this, cancellationToken);
            input.AudioFrameReceived -= ForwardFrame;
        }

        public async ValueTask DisposeAsync() => await StopAsync();
    }
}
