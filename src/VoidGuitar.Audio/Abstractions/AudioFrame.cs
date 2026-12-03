namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Mono PCM float32 frame delivered by an <see cref="IAudioInputService"/>.
/// Consumers that retain samples past the callback return should copy <see cref="Samples"/>,
/// as implementations may reuse the backing buffer across frames for zero-allocation capture.
/// </summary>
public readonly record struct AudioFrame(
    ReadOnlyMemory<float> Samples,
    int SampleRate,
    long SamplePosition);
