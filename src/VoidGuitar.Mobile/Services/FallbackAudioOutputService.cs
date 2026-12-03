using System.Buffers;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Mobile.Services;

/// <summary>
/// Timer-driven fallback <see cref="IAudioOutputService"/> used on targets without a native audio backend
/// (such as MacCatalyst when built without an Apple audio renderer), advancing the sample-accurate clock cleanly.
/// </summary>
public sealed class FallbackAudioOutputService : IAudioOutputService
{
    private const int ChunkSize = 512;

    private readonly Lock _sync = new();

    private IAudioOutputSource? _source;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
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

            SampleRate = sampleRate;
            Interlocked.Exchange(ref _samplePosition, 0);
            _cts = new CancellationTokenSource();
            IsRunning = true;
            _loopTask = RunLoopAsync(sampleRate, _cts.Token);
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource? cts;
        Task? loop;

        lock (_sync)
        {
            cts = _cts;
            loop = _loopTask;
            _cts = null;
            _loopTask = null;
            IsRunning = false;
        }

        if (cts is not null)
        {
            await cts.CancelAsync();
            cts.Dispose();
        }

        if (loop is not null)
        {
            try
            {
                await loop.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private async Task RunLoopAsync(int sampleRate, CancellationToken ct)
    {
        float[] buffer = ArrayPool<float>.Shared.Rent(ChunkSize);
        long pos = 0;

        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds((double)ChunkSize / sampleRate * 1000.0));
            while (await timer.WaitForNextTickAsync(ct))
            {
                Span<float> span = buffer.AsSpan(0, ChunkSize);
                IAudioOutputSource? source = Volatile.Read(ref _source);
                if (source is not null)
                {
                    source.RenderSamples(span, pos, sampleRate);
                }
                else
                {
                    span.Clear();
                }

                pos += ChunkSize;
                Interlocked.Exchange(ref _samplePosition, pos);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync();
    }
}
