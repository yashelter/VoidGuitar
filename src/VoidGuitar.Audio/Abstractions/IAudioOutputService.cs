namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Platform-agnostic contract for low-latency audio output (metronome clicks and chord audio previews).
/// </summary>
public interface IAudioOutputService : IAsyncDisposable
{
    bool IsRunning { get; }
    int SampleRate { get; }
    long SamplePosition { get; }

    Task StartAsync(int sampleRate = 48000, CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    void SetOutputSource(IAudioOutputSource? source);
}
