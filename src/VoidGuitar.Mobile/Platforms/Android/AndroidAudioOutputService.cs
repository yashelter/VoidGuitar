using Android.Media;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Mobile.Platforms.Android;

/// <summary>
/// Low-latency Android <see cref="IAudioOutputService"/> backed by <see cref="AudioTrack"/>
/// using float32 mono PCM and an allocation-free pull loop.
/// </summary>
public sealed class AndroidAudioOutputService : IAudioOutputService
{
    private const int ChunkSampleCount = 512;

    private readonly Lock _sync = new();

    private IAudioOutputSource? _source;
    private AudioTrack? _audioTrack;
    private CancellationTokenSource? _renderCts;
    private Thread? _renderThread;
    private float[] _renderBuffer = new float[ChunkSampleCount];
    private long _samplePosition;
    private bool _disposed;

    public bool IsRunning { get; private set; }
    public int SampleRate { get; private set; } = 48000;
    public long SamplePosition => Interlocked.Read(ref _samplePosition);

    public void SetOutputSource(IAudioOutputSource? source)
    {
        Volatile.Write(ref _source, source);
    }

    public Task StartAsync(int sampleRate = 48000, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (IsRunning)
            {
                return Task.CompletedTask;
            }

            int actualRate = ResolveSupportedSampleRate(sampleRate);
            int minBytes = AudioTrack.GetMinBufferSize(actualRate, ChannelOut.Mono, Encoding.PcmFloat);
            if (minBytes <= 0)
            {
                minBytes = ChunkSampleCount * sizeof(float) * 2;
            }

            int bufferBytes = Math.Max(minBytes, ChunkSampleCount * sizeof(float) * 2);

            AudioAttributes attributes = new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Media)!
                .SetContentType(AudioContentType.Music)!
                .Build()!;

            AudioFormat format = new AudioFormat.Builder()
                .SetEncoding(Encoding.PcmFloat)!
                .SetSampleRate(actualRate)!
                .SetChannelMask(ChannelOut.Mono)!
                .Build()!;

            AudioTrack.Builder builder = new AudioTrack.Builder()
                .SetAudioAttributes(attributes)!
                .SetAudioFormat(format)!
                .SetBufferSizeInBytes(bufferBytes)!
                .SetTransferMode(AudioTrackMode.Stream)!;

            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                builder.SetPerformanceMode(AudioTrackPerformanceMode.LowLatency);
            }

            AudioTrack track = builder.Build();
            if (track.State != AudioTrackState.Initialized)
            {
                track.Release();
                track.Dispose();
                throw new InvalidOperationException($"Failed to initialize Android AudioTrack at {actualRate} Hz.");
            }

            if (_renderBuffer.Length != ChunkSampleCount)
            {
                _renderBuffer = new float[ChunkSampleCount];
            }

            Interlocked.Exchange(ref _samplePosition, 0);
            SampleRate = actualRate;
            _audioTrack = track;
            var cts = new CancellationTokenSource();
            _renderCts = cts;
            IsRunning = true;

            track.Play();

            var thread = new Thread(() => RenderLoop(track, actualRate, cts.Token))
            {
                IsBackground = true,
                Name = "VoidGuitar.AndroidAudioOut",
                Priority = System.Threading.ThreadPriority.Highest
            };
            _renderThread = thread;
            thread.Start();
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StopInternal();
        return Task.CompletedTask;
    }

    private void StopInternal()
    {
        AudioTrack? track;
        CancellationTokenSource? cts;
        Thread? thread;

        lock (_sync)
        {
            track = _audioTrack;
            cts = _renderCts;
            thread = _renderThread;
            _audioTrack = null;
            _renderCts = null;
            _renderThread = null;
            IsRunning = false;
        }

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
            }
        }

        if (track is not null)
        {
            try
            {
                track.Pause();
                track.Flush();
                track.Stop();
            }
            catch
            {
            }
        }

        if (thread is not null && thread != Thread.CurrentThread)
        {
            thread.Join(TimeSpan.FromMilliseconds(500));
        }

        if (track is not null)
        {
            try
            {
                track.Release();
                track.Dispose();
            }
            catch
            {
            }
        }

        cts?.Dispose();
    }

    private void RenderLoop(AudioTrack track, int sampleRate, CancellationToken ct)
    {
        long currentPosition = 0;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                Span<float> span = _renderBuffer.AsSpan();
                IAudioOutputSource? source = Volatile.Read(ref _source);
                if (source is not null)
                {
                    source.RenderSamples(span, currentPosition, sampleRate);
                }
                else
                {
                    span.Clear();
                }

                int written = track.Write(_renderBuffer, 0, _renderBuffer.Length, WriteMode.Blocking);
                if (written <= 0)
                {
                    break;
                }

                currentPosition += written;
                Interlocked.Exchange(ref _samplePosition, currentPosition);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_audioTrack, track))
                {
                    IsRunning = false;
                }
            }
        }
    }

    private static int ResolveSupportedSampleRate(int preferredSampleRate)
    {
        if (AudioTrack.GetMinBufferSize(preferredSampleRate, ChannelOut.Mono, Encoding.PcmFloat) > 0)
        {
            return preferredSampleRate;
        }

        int nativeRate = AudioTrack.GetNativeOutputSampleRate(global::Android.Media.Stream.Music);
        if (nativeRate > 0 && AudioTrack.GetMinBufferSize(nativeRate, ChannelOut.Mono, Encoding.PcmFloat) > 0)
        {
            return nativeRate;
        }

        return 44100;
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        StopInternal();
        return ValueTask.CompletedTask;
    }
}
