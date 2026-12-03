namespace VoidGuitar.Audio;

/// <summary>
/// Configuration options for <see cref="SimulatedAudioInputService"/>.
/// </summary>
public sealed record SimulatedAudioInputOptions
{
    public static SimulatedAudioInputOptions DeterministicDefault { get; } = new();

    public int DefaultSampleRate { get; init; } = 48000;
    public int FrameSize { get; init; } = 1024;

    /// <summary>
    /// When true, <see cref="SimulatedAudioInputService.StartAsync"/> runs a background timer loop
    /// delivering frames in real time (useful for no-mic UI mode). Keep false in deterministic unit tests.
    /// </summary>
    public bool RealTimePacing { get; init; } = false;

    /// <summary>
    /// Ambient noise floor amplitude emitted in real-time mode when no queued signal is playing.
    /// </summary>
    public float IdleNoiseAmplitude { get; init; } = 0.0002f;
}
