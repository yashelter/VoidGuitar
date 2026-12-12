namespace VoidGuitar.Audio;

/// <summary>
/// Thread-safe, zero-allocation blanking window (±25 ms default around metronome BeatTimestamp)
/// that suppresses microphone onset false triggers caused by speaker metronome clicks.
/// </summary>
public sealed class MetronomeBlankingWindow
{
    private const int Capacity = 128;
    private readonly TimeProvider? _clock;
    private long _latencyTicks;

    public TimeSpan MeasuredLatency
    {
        get => TimeSpan.FromTicks(Interlocked.Read(ref _latencyTicks));
        set => Interlocked.Exchange(ref _latencyTicks, value.Ticks);
    }

    private TimeSpan Now => _clock!.GetElapsedTime(0, _clock.GetTimestamp());

    public void RecordLiveBeat(TimeSpan offset = default)
    {
        if (_clock is not null)
        {
            RecordBeatTimestamp(Now + offset + MeasuredLatency);
        }
    }

    internal void RecordOutputBeat(long beat, long bufferStart, int sampleRate)
    {
        if (_clock is null)
        {
            RecordBeat(beat, sampleRate);
        }
        else
        {
            RecordLiveBeat(TimeSpan.FromSeconds((beat - bufferStart) / (double)sampleRate));
        }
    }

    internal bool IsInputBlanked(long sample, int length, int sampleRate, int remainingSamples)
    {
        if (_clock is null)
        {
            return IsBlanked(sample, length, sampleRate);
        }

        TimeSpan duration = TimeSpan.FromSeconds(length / (double)sampleRate);
        TimeSpan end = Now - TimeSpan.FromSeconds(remainingSamples / (double)sampleRate);
        return IsBlanked(end - duration, duration);
    }

    private readonly long[] _beatSamplePositions = new long[Capacity];
    private readonly int[] _beatSampleRates = new int[Capacity];
    private readonly long[] _beatTimestampsTicks = new long[Capacity];
    private readonly Lock _sync = new();

    private int _sampleHead;
    private int _sampleCount;
    private int _timestampHead;
    private int _timestampCount;

    public MetronomeBlankingWindow(double halfWindowMs = 25.0, TimeProvider? clock = null)
    {
        if (halfWindowMs < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(halfWindowMs));
        }

        _clock = clock;
        HalfWindowMs = halfWindowMs;
    }

    public bool Enabled { get; set; } = true;
    public double HalfWindowMs { get; set; }

    public void RecordBeat(long beatSamplePosition, int sampleRate)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        lock (_sync)
        {
            _beatSamplePositions[_sampleHead] = beatSamplePosition;
            _beatSampleRates[_sampleHead] = sampleRate;
            _sampleHead = (_sampleHead + 1) % Capacity;
            if (_sampleCount < Capacity)
            {
                _sampleCount++;
            }
        }
    }

    public void RecordBeatTimestamp(TimeSpan beatTimestamp)
    {
        lock (_sync)
        {
            _beatTimestampsTicks[_timestampHead] = beatTimestamp.Ticks;
            _timestampHead = (_timestampHead + 1) % Capacity;
            if (_timestampCount < Capacity)
            {
                _timestampCount++;
            }
        }
    }

    public bool IsBlanked(long frameStartSample, int frameLength, int sampleRate)
    {
        if (!Enabled || HalfWindowMs <= 0.0 || sampleRate <= 0)
        {
            return false;
        }

        long frameEndSample = frameStartSample + Math.Max(1, frameLength);
        double halfWindowSec = HalfWindowMs / 1000.0;

        lock (_sync)
        {
            for (int i = 0; i < _sampleCount; i++)
            {
                int idx = (_sampleHead - 1 - i + Capacity) % Capacity;
                long beatSample = _beatSamplePositions[idx];
                int beatRate = _beatSampleRates[idx];

                long normalizedBeatSample = beatRate == sampleRate
                    ? beatSample
                    : (long)Math.Round((double)beatSample * sampleRate / beatRate);

                long halfWindowSamples = (long)Math.Ceiling(halfWindowSec * sampleRate);
                long windowStart = normalizedBeatSample - halfWindowSamples;
                long windowEnd = normalizedBeatSample + halfWindowSamples;

                if (frameEndSample > windowStart && frameStartSample <= windowEnd)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public bool IsBlanked(TimeSpan frameTimestamp, TimeSpan frameDuration = default)
    {
        if (!Enabled || HalfWindowMs <= 0.0)
        {
            return false;
        }

        long halfTicks = TimeSpan.FromMilliseconds(HalfWindowMs).Ticks;
        long frameStartTicks = frameTimestamp.Ticks;
        long frameEndTicks = frameStartTicks + Math.Max(1L, frameDuration.Ticks);

        lock (_sync)
        {
            for (int i = 0; i < _timestampCount; i++)
            {
                int idx = (_timestampHead - 1 - i + Capacity) % Capacity;
                long beatTicks = _beatTimestampsTicks[idx];
                if (frameEndTicks > beatTicks - halfTicks && frameStartTicks <= beatTicks + halfTicks)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public void Clear()
    {
        lock (_sync)
        {
            _sampleHead = 0;
            _sampleCount = 0;
            _timestampHead = 0;
            _timestampCount = 0;
        }
    }
}
