namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Pull-based, allocation-free mono PCM float32 sample source for sample-accurate mixing
/// on native audio output engines (Android AudioTrack, Windows NAudio/WASAPI, iOS AVAudioEngine).
/// </summary>
public interface IAudioOutputSource
{
    /// <summary>
    /// Fills <paramref name="destination"/> with mono PCM samples in [-1, 1] starting at <paramref name="samplePosition"/>.
    /// Must write or zero-fill the entire span without heap allocations and return the number of active samples produced.
    /// </summary>
    int RenderSamples(Span<float> destination, long samplePosition, int sampleRate);
}
