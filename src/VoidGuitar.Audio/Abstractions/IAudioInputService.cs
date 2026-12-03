namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Platform-agnostic contract for capturing mono float32 guitar audio from microphones,
/// USB audio interfaces, or simulated sources.
/// </summary>
public interface IAudioInputService : IAsyncDisposable
{
    AudioDeviceInfo? SelectedDevice { get; }
    AudioInputStatus Status { get; }
    SignalLevelMetrics CurrentLevel { get; }
    int SampleRate { get; }

    /// <summary>
    /// Raised synchronously on the capture thread when a new mono float32 audio frame is available.
    /// </summary>
    event Action<AudioFrame>? AudioFrameReceived;

    /// <summary>
    /// Raised when <see cref="Status"/> changes.
    /// </summary>
    event Action<AudioInputStatus>? StatusChanged;

    Task<IReadOnlyList<AudioDeviceInfo>> GetInputDevicesAsync(CancellationToken cancellationToken = default);
    Task<bool> SelectDeviceAsync(string deviceId, CancellationToken cancellationToken = default);
    Task StartAsync(int preferredSampleRate = 48000, CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}
