using System.Buffers;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

/// <summary>
/// Deterministic and real-time-capable <see cref="IAudioInputService"/> for unit tests and manual/no-mic mode.
/// </summary>
public sealed class SimulatedAudioInputService : IAudioInputService
{
    private readonly SimulatedAudioInputOptions _options;
    private readonly SignalLevelAnalyzer _levelAnalyzer = new();
    private readonly List<AudioDeviceInfo> _devices;
    private readonly Queue<float> _sampleQueue = new();
    private readonly object _sync = new();

    private CancellationTokenSource? _streamCts;
    private Task? _streamTask;
    private float[] _frameBuffer;
    private long _samplePosition;
    private int _noiseSeed = 1337;

    public SimulatedAudioInputService(SimulatedAudioInputOptions? options = null)
    {
        _options = options ?? SimulatedAudioInputOptions.DeterministicDefault;
        if (_options.FrameSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "FrameSize must be positive.");
        }

        if (_options.DefaultSampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "DefaultSampleRate must be positive.");
        }

        SampleRate = _options.DefaultSampleRate;
        _frameBuffer = new float[_options.FrameSize];

        var defaultDevice = new AudioDeviceInfo(
            Id: "sim-guitar-0",
            Name: "Simulated Guitar Input",
            Kind: AudioDeviceKind.Simulated,
            DefaultSampleRate: _options.DefaultSampleRate,
            MaxChannels: 1,
            IsDefault: true);

        _devices = [defaultDevice];
        SelectedDevice = defaultDevice;
    }

    public AudioDeviceInfo? SelectedDevice { get; private set; }
    public AudioInputStatus Status { get; private set; } = AudioInputStatus.Stopped;
    public SignalLevelMetrics CurrentLevel { get; private set; } = SignalLevelMetrics.Silence;
    public int SampleRate { get; private set; }

    public int QueuedSampleCount
    {
        get
        {
            lock (_sync)
            {
                return _sampleQueue.Count;
            }
        }
    }

    public event Action<AudioFrame>? AudioFrameReceived;
    public event Action<AudioInputStatus>? StatusChanged;

    public Task<IReadOnlyList<AudioDeviceInfo>> GetInputDevicesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            return Task.FromResult<IReadOnlyList<AudioDeviceInfo>>(_devices.ToArray());
        }
    }

    public Task<bool> SelectDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            AudioDeviceInfo? match = _devices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.Ordinal));
            if (match is null)
            {
                return Task.FromResult(false);
            }

            SelectedDevice = match;
            return Task.FromResult(true);
        }
    }

    public Task StartAsync(int preferredSampleRate = 48000, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (preferredSampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(preferredSampleRate));
        }

        lock (_sync)
        {
            if (Status == AudioInputStatus.PermissionDenied)
            {
                return Task.CompletedTask;
            }

            SampleRate = preferredSampleRate;
            if (Status == AudioInputStatus.Running)
            {
                return Task.CompletedTask;
            }

            SetStatusLocked(AudioInputStatus.Running);

            if (_options.RealTimePacing)
            {
                _streamCts = new CancellationTokenSource();
                _streamTask = RunRealTimeLoopAsync(_streamCts.Token);
            }
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource? cts;
        Task? loopTask;

        lock (_sync)
        {
            cts = _streamCts;
            loopTask = _streamTask;
            _streamCts = null;
            _streamTask = null;

            if (Status == AudioInputStatus.Running)
            {
                SetStatusLocked(AudioInputStatus.Stopped);
            }

            CurrentLevel = SignalLevelMetrics.Silence;
        }

        if (cts is not null)
        {
            await cts.CancelAsync();
            cts.Dispose();
        }

        if (loopTask is not null)
        {
            try
            {
                await loopTask.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>
    /// Enqueues mono samples into the simulated input queue for deterministic or real-time delivery.
    /// </summary>
    public void EnqueueSamples(ReadOnlySpan<float> samples)
    {
        lock (_sync)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                _sampleQueue.Enqueue(samples[i]);
            }
        }
    }

    /// <summary>
    /// Clears any queued samples and resets the sample counter.
    /// </summary>
    public void ResetQueue()
    {
        lock (_sync)
        {
            _sampleQueue.Clear();
            _samplePosition = 0;
            CurrentLevel = SignalLevelMetrics.Silence;
        }
    }

    /// <summary>
    /// Synchronously delivers queued frames through <see cref="AudioFrameReceived"/> for deterministic unit tests.
    /// </summary>
    /// <returns>Total number of frames emitted.</returns>
    public int PumpAvailableFrames(int? frameSize = null, bool flushPartialWithZeroPadding = false)
    {
        int size = frameSize ?? _options.FrameSize;
        if (size <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameSize));
        }

        int framesEmitted = 0;
        while (PumpNextFrame(size, flushPartialWithZeroPadding))
        {
            framesEmitted++;
        }

        return framesEmitted;
    }

    /// <summary>
    /// Synchronously delivers a single frame if sufficient samples are queued (or padded tail when enabled).
    /// </summary>
    public bool PumpNextFrame(int? frameSize = null, bool flushPartialWithZeroPadding = false)
    {
        int size = frameSize ?? _options.FrameSize;
        if (size <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameSize));
        }

        long frameStartPos;
        int sampleRate;

        lock (_sync)
        {
            if (Status != AudioInputStatus.Running)
            {
                return false;
            }

            if (_sampleQueue.Count == 0)
            {
                return false;
            }

            if (_sampleQueue.Count < size && !flushPartialWithZeroPadding)
            {
                return false;
            }

            if (_frameBuffer.Length != size)
            {
                _frameBuffer = new float[size];
            }

            int toCopy = Math.Min(size, _sampleQueue.Count);
            for (int i = 0; i < toCopy; i++)
            {
                _frameBuffer[i] = _sampleQueue.Dequeue();
            }

            if (toCopy < size)
            {
                Array.Clear(_frameBuffer, toCopy, size - toCopy);
            }

            frameStartPos = _samplePosition;
            _samplePosition += size;
            sampleRate = SampleRate;
            CurrentLevel = _levelAnalyzer.Analyze(_frameBuffer);
        }

        var frame = new AudioFrame(new ReadOnlyMemory<float>(_frameBuffer, 0, size), sampleRate, frameStartPos);
        AudioFrameReceived?.Invoke(frame);
        return true;
    }

    /// <summary>
    /// Injects a status transition (e.g., <see cref="AudioInputStatus.PermissionDenied"/> or
    /// <see cref="AudioInputStatus.DeviceDisconnected"/>) for fault-handling tests and UI diagnostics.
    /// </summary>
    public void SimulateStatus(AudioInputStatus status)
    {
        lock (_sync)
        {
            SetStatusLocked(status);
        }
    }

    /// <summary>
    /// Replaces or registers simulated devices (useful for testing USB audio interface switching).
    /// </summary>
    public void SetSimulatedDevices(IEnumerable<AudioDeviceInfo> devices)
    {
        lock (_sync)
        {
            _devices.Clear();
            _devices.AddRange(devices);
            if (SelectedDevice is null || !_devices.Any(d => d.Id == SelectedDevice.Id))
            {
                SelectedDevice = _devices.FirstOrDefault(d => d.IsDefault) ?? _devices.FirstOrDefault();
            }
        }
    }

    private async Task RunRealTimeLoopAsync(CancellationToken cancellationToken)
    {
        int size = _options.FrameSize;
        var buffer = ArrayPool<float>.Shared.Rent(size);

        try
        {
            double frameDurationMs = (double)size / SampleRate * 1000.0;
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Math.Max(1.0, frameDurationMs)));

            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                long frameStartPos;
                int sampleRate;

                lock (_sync)
                {
                    if (Status != AudioInputStatus.Running)
                    {
                        break;
                    }

                    if (_sampleQueue.Count > 0)
                    {
                        int toCopy = Math.Min(size, _sampleQueue.Count);
                        for (int i = 0; i < toCopy; i++)
                        {
                            buffer[i] = _sampleQueue.Dequeue();
                        }

                        if (toCopy < size)
                        {
                            FillIdleNoise(buffer.AsSpan(toCopy, size - toCopy));
                        }
                    }
                    else
                    {
                        FillIdleNoise(buffer.AsSpan(0, size));
                    }

                    frameStartPos = _samplePosition;
                    _samplePosition += size;
                    sampleRate = SampleRate;
                    CurrentLevel = _levelAnalyzer.Analyze(buffer.AsSpan(0, size));
                }

                var frame = new AudioFrame(new ReadOnlyMemory<float>(buffer, 0, size), sampleRate, frameStartPos);
                AudioFrameReceived?.Invoke(frame);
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

    private void FillIdleNoise(Span<float> destination)
    {
        float amp = _options.IdleNoiseAmplitude;
        if (amp <= 0f)
        {
            destination.Clear();
            return;
        }

        for (int i = 0; i < destination.Length; i++)
        {
            _noiseSeed = unchecked(_noiseSeed * 1664525 + 1013904223);
            float normalized = ((_noiseSeed >> 8) & 0xFFFF) / 32768f - 1f;
            destination[i] = normalized * amp;
        }
    }

    private void SetStatusLocked(AudioInputStatus newStatus)
    {
        if (Status == newStatus)
        {
            return;
        }

        Status = newStatus;
        StatusChanged?.Invoke(newStatus);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }
}
