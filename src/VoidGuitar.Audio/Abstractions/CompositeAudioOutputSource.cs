using System.Buffers;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

/// <summary>
/// Allocation-free mixer combining multiple <see cref="IAudioOutputSource"/> instances
/// into a single <see cref="IAudioOutputSource"/> for <see cref="IAudioOutputService"/>.
/// </summary>
public sealed class CompositeAudioOutputSource : IAudioOutputSource
{
    private readonly List<IAudioOutputSource> _sources = [];
    private readonly Lock _sync = new();
    private volatile IAudioOutputSource[] _snapshot = [];

    public float MasterGain { get; set; } = 1.0f;

    public void AddSource(IAudioOutputSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        lock (_sync)
        {
            if (!_sources.Contains(source))
            {
                _sources.Add(source);
                _snapshot = [.. _sources];
            }
        }
    }

    public bool RemoveSource(IAudioOutputSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        lock (_sync)
        {
            bool removed = _sources.Remove(source);
            if (removed)
            {
                _snapshot = [.. _sources];
            }

            return removed;
        }
    }

    public int RenderSamples(Span<float> destination, long samplePosition, int sampleRate)
    {
        destination.Clear();
        IAudioOutputSource[] sources = _snapshot;
        if (sources.Length == 0 || destination.IsEmpty)
        {
            return 0;
        }

        float[] scratch = ArrayPool<float>.Shared.Rent(destination.Length);
        try
        {
            Span<float> scratchSpan = scratch.AsSpan(0, destination.Length);
            int maxActive = 0;

            for (int s = 0; s < sources.Length; s++)
            {
                int active = sources[s].RenderSamples(scratchSpan, samplePosition, sampleRate);
                if (active > maxActive)
                {
                    maxActive = active;
                }

                for (int i = 0; i < active; i++)
                {
                    destination[i] += scratchSpan[i];
                }
            }

            float gain = Math.Clamp(MasterGain, 0f, 2f);
            for (int i = 0; i < destination.Length; i++)
            {
                destination[i] = Math.Clamp(destination[i] * gain, -1f, 1f);
            }

            return maxActive;
        }
        finally
        {
            ArrayPool<float>.Shared.Return(scratch);
        }
    }
}
