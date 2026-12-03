using System.Buffers;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Mobile.Platforms.Windows;

/// <summary>
/// Windows low-latency WASAPI audio output service built on <c>NAudio 3.3.0</c>
/// (<see cref="WasapiPlayerBuilder"/> + <see cref="IWaveProvider"/>).
/// </summary>
public sealed class WindowsAudioOutputService : IAudioOutputService
{
    private const int PreallocatedMonoSamples = 8192;

    private readonly Lock _sync = new();

    private IAudioOutputSource? _source;
    private MMDevice? _device;
    private WasapiPlayer? _player;
    private float[] _monoScratch = new float[PreallocatedMonoSamples];
    private long _samplePosition;
    private int _sampleRate = 48000;
    private bool _disposed;

    public bool IsRunning { get; private set; }
    public int SampleRate => _sampleRate;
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

            using MMDeviceEnumerator enumerator = new();
            if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out MMDevice? device) || device is null)
            {
                throw new InvalidOperationException("No active Windows audio output device is available.");
            }

            WasapiPlayer? player = null;
            try
            {
                if (_monoScratch.Length < PreallocatedMonoSamples)
                {
                    _monoScratch = new float[PreallocatedMonoSamples];
                }

                player = StartPlayerWithFallback(device, sampleRate);
                _device = device;
                _player = player;
                IsRunning = true;
            }
            catch
            {
                player?.Dispose();
                device.Dispose();
                throw;
            }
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
        WasapiPlayer? player;
        MMDevice? device;

        lock (_sync)
        {
            player = _player;
            device = _device;
            _player = null;
            _device = null;
            IsRunning = false;
        }

        if (player is not null)
        {
            try
            {
                if (player.PlaybackState != PlaybackState.Stopped)
                {
                    player.Stop();
                }
            }
            catch
            {
            }

            try
            {
                player.Dispose();
            }
            catch
            {
            }
        }

        try
        {
            device?.Dispose();
        }
        catch
        {
        }
    }

    private int RenderIntoBuffer(Span<byte> buffer, WaveFormat format)
    {
        int channels = Math.Max(1, format.Channels);
        int bytesPerFrame = sizeof(float) * channels;
        int frameCount = buffer.Length / bytesPerFrame;
        if (frameCount <= 0)
        {
            buffer.Clear();
            return 0;
        }

        int totalBytes = frameCount * bytesPerFrame;
        Span<float> floatDest = MemoryMarshal.Cast<byte, float>(buffer.Slice(0, totalBytes));
        long pos = Interlocked.Read(ref _samplePosition);
        IAudioOutputSource? source = Volatile.Read(ref _source);

        if (channels == 1)
        {
            if (source is not null)
            {
                source.RenderSamples(floatDest, pos, format.SampleRate);
            }
            else
            {
                floatDest.Clear();
            }
        }
        else if (frameCount <= _monoScratch.Length)
        {
            Span<float> monoSpan = _monoScratch.AsSpan(0, frameCount);
            if (source is not null)
            {
                source.RenderSamples(monoSpan, pos, format.SampleRate);
            }
            else
            {
                monoSpan.Clear();
            }

            ExpandMonoToChannels(monoSpan, floatDest, channels);
        }
        else
        {
            float[] rented = ArrayPool<float>.Shared.Rent(frameCount);
            try
            {
                Span<float> monoSpan = rented.AsSpan(0, frameCount);
                if (source is not null)
                {
                    source.RenderSamples(monoSpan, pos, format.SampleRate);
                }
                else
                {
                    monoSpan.Clear();
                }

                ExpandMonoToChannels(monoSpan, floatDest, channels);
            }
            finally
            {
                ArrayPool<float>.Shared.Return(rented);
            }
        }

        Interlocked.Exchange(ref _samplePosition, pos + frameCount);
        return totalBytes;
    }

    private static void ExpandMonoToChannels(ReadOnlySpan<float> mono, Span<float> interleaved, int channels)
    {
        for (int f = 0; f < mono.Length; f++)
        {
            float sample = mono[f];
            int baseIdx = f * channels;
            for (int c = 0; c < channels; c++)
            {
                interleaved[baseIdx + c] = sample;
            }
        }
    }

    private WasapiPlayer StartPlayerWithFallback(MMDevice device, int requestedSampleRate)
    {
        WasapiPlayer? candidate = null;
        try
        {
            candidate = new WasapiPlayerBuilder()
                .WithDevice(device)
                .WithDefaultDeviceStreamRouting()
                .WithSharedMode()
                .WithLowLatency(true)
                .WithEventSync()
                .WithLatency(20)
                .WithMmcssThreadPriority("Pro Audio")
                .Build();

            InitAndPlay(candidate, requestedSampleRate);
            return candidate;
        }
        catch
        {
            candidate?.Dispose();

            WasapiPlayer fallback = new WasapiPlayerBuilder()
                .WithDevice(device)
                .WithSharedMode()
                .WithEventSync()
                .WithLatency(50)
                .Build();

            try
            {
                InitAndPlay(fallback, requestedSampleRate);
                return fallback;
            }
            catch
            {
                fallback.Dispose();
                throw;
            }
        }
    }

    private void InitAndPlay(WasapiPlayer player, int requestedSampleRate)
    {
        WaveFormat targetFormat = ResolveOutputWaveFormat(player, requestedSampleRate);
        Interlocked.Exchange(ref _samplePosition, 0);
        _sampleRate = targetFormat.SampleRate;

        var provider = new OutputWaveProvider(this, targetFormat);
        player.Init(provider);
        player.Play();
    }

    private static WaveFormat ResolveOutputWaveFormat(WasapiPlayer player, int requestedSampleRate)
    {
        WaveFormat preferredMono = WaveFormat.CreateIeeeFloatWaveFormat(requestedSampleRate, 1);
        if (player.IsFormatSupported(preferredMono))
        {
            return preferredMono;
        }

        WaveFormat mix = player.DeviceMixFormat;
        WaveFormat mixFloat = WaveFormat.CreateIeeeFloatWaveFormat(
            mix.SampleRate > 0 ? mix.SampleRate : requestedSampleRate,
            Math.Max(1, mix.Channels));

        if (player.IsFormatSupported(mixFloat))
        {
            return mixFloat;
        }

        WaveFormat mixRateMono = WaveFormat.CreateIeeeFloatWaveFormat(mixFloat.SampleRate, 1);
        if (player.IsFormatSupported(mixRateMono))
        {
            return mixRateMono;
        }

        return mixFloat;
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

    private sealed class OutputWaveProvider(WindowsAudioOutputService owner, WaveFormat waveFormat) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = waveFormat;

        public int Read(Span<byte> buffer)
        {
            return owner.RenderIntoBuffer(buffer, WaveFormat);
        }
    }
}
