using System.Runtime.InteropServices;
using AudioToolbox;
using AVFoundation;
using Foundation;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Mobile.Platforms.iOS;

/// <summary>
/// Low-latency iOS <see cref="IAudioOutputService"/> backed by <see cref="AVAudioEngine"/>
/// and <see cref="AVAudioSourceNode"/> pull rendering.
/// </summary>
public sealed class IosAudioOutputService : IAudioOutputService
{
    private const int PreallocatedBufferFrames = 8192;

    private readonly Lock _sync = new();

    private IAudioOutputSource? _source;
    private AVAudioEngine? _engine;
    private AVAudioSourceNode? _sourceNode;
    private float[] _renderBuffer = new float[PreallocatedBufferFrames];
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

            AVAudioSession session = AVAudioSession.SharedInstance();
            session.SetCategory(
                AVAudioSessionCategory.PlayAndRecord,
                AVAudioSessionCategoryOptions.DefaultToSpeaker | AVAudioSessionCategoryOptions.AllowBluetoothA2DP,
                out _);
            session.SetMode(AVAudioSessionMode.Measurement, out _);
            session.SetPreferredSampleRate(sampleRate, out _);
            session.SetActive(true, out _);

            int actualRate = session.SampleRate > 0 ? (int)Math.Round(session.SampleRate) : sampleRate;
            var format = new AVAudioFormat(AVAudioCommonFormat.PCMFloat32, actualRate, 1, false);

            if (_renderBuffer.Length < PreallocatedBufferFrames)
            {
                _renderBuffer = new float[PreallocatedBufferFrames];
            }

            Interlocked.Exchange(ref _samplePosition, 0);
            _sampleRate = actualRate;

            var engine = new AVAudioEngine();
            var sourceNode = new AVAudioSourceNode(format, RenderAudioCallback);

            engine.AttachNode(sourceNode);
            engine.Connect(sourceNode, engine.MainMixerNode, format);
            engine.Prepare();

            if (!engine.StartAndReturnError(out NSError? error) || error is not null)
            {
                engine.DetachNode(sourceNode);
                sourceNode.Dispose();
                engine.Dispose();
                throw new InvalidOperationException($"Failed to start iOS AVAudioEngine output: {error?.LocalizedDescription ?? "unknown error"}");
            }

            _sourceNode = sourceNode;
            _engine = engine;
            IsRunning = true;
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StopInternal();
        return Task.CompletedTask;
    }

    private int RenderAudioCallback(
        ref bool isSilence,
        ref AudioTimeStamp timestamp,
        uint frameCount,
        ref AudioBuffers outputData)
    {
        int frames = (int)frameCount;
        if (frames <= 0)
        {
            isSilence = true;
            return 0;
        }

        if (frames > _renderBuffer.Length)
        {
            _renderBuffer = new float[frames];
        }

        Span<float> span = _renderBuffer.AsSpan(0, frames);
        long pos = Interlocked.Read(ref _samplePosition);
        IAudioOutputSource? source = Volatile.Read(ref _source);

        int active = 0;
        if (source is not null)
        {
            active = source.RenderSamples(span, pos, _sampleRate);
        }
        else
        {
            span.Clear();
        }

        isSilence = active == 0;
        Interlocked.Exchange(ref _samplePosition, pos + frames);

        for (int i = 0; i < outputData.Count; i++)
        {
            AudioBuffer buf = outputData[i];
            if (buf.Data == IntPtr.Zero)
            {
                continue;
            }

            int maxFloats = buf.DataByteSize / sizeof(float);
            int copyCount = Math.Min(frames, maxFloats);
            if (copyCount > 0)
            {
                Marshal.Copy(_renderBuffer, 0, buf.Data, copyCount);
            }
        }

        return 0;
    }

    private void StopInternal()
    {
        AVAudioEngine? engine;
        AVAudioSourceNode? sourceNode;

        lock (_sync)
        {
            engine = _engine;
            sourceNode = _sourceNode;
            _engine = null;
            _sourceNode = null;
            IsRunning = false;
        }

        if (engine is not null)
        {
            try
            {
                engine.Stop();
            }
            catch
            {
            }

            if (sourceNode is not null)
            {
                try
                {
                    engine.DetachNode(sourceNode);
                }
                catch
                {
                }

                sourceNode.Dispose();
            }

            engine.Dispose();
        }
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
