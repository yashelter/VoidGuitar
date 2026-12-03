using System.Diagnostics;

namespace VoidGuitar.Audio;

/// <summary>
/// Computes BPM from the most recent 4–8 user taps with automatic stale-gap reset.
/// </summary>
public sealed class TapTempoCalculator
{
    private readonly double[] _tapSeconds;
    private readonly Lock _sync = new();

    private int _count;
    private int _head;
    private double _lastTapSeconds = double.NaN;

    public TapTempoCalculator(
        int maxTaps = 8,
        double minBpm = 20.0,
        double maxBpm = 260.0,
        double resetGapSeconds = 3.2)
    {
        if (maxTaps is < 2 or > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(maxTaps), "MaxTaps must be between 2 and 32.");
        }

        _tapSeconds = new double[maxTaps];
        MinBpm = minBpm;
        MaxBpm = maxBpm;
        ResetGapSeconds = resetGapSeconds;
    }

    public double MinBpm { get; }
    public double MaxBpm { get; }
    public double ResetGapSeconds { get; }

    public int TapCount
    {
        get
        {
            lock (_sync)
            {
                return _count;
            }
        }
    }

    public double? CurrentBpm
    {
        get
        {
            lock (_sync)
            {
                return ComputeBpmLocked();
            }
        }
    }

    public double? RecordTap()
        => RecordTap(TimeSpan.FromSeconds((double)Stopwatch.GetTimestamp() / Stopwatch.Frequency));

    public double? RecordTap(TimeSpan timestamp)
    {
        double seconds = timestamp.TotalSeconds;
        lock (_sync)
        {
            if (!double.IsNaN(_lastTapSeconds))
            {
                double delta = seconds - _lastTapSeconds;
                if (delta <= 0.0 || delta > ResetGapSeconds)
                {
                    _count = 0;
                    _head = 0;
                }
            }

            _tapSeconds[_head] = seconds;
            _head = (_head + 1) % _tapSeconds.Length;
            if (_count < _tapSeconds.Length)
            {
                _count++;
            }

            _lastTapSeconds = seconds;
            return ComputeBpmLocked();
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _count = 0;
            _head = 0;
            _lastTapSeconds = double.NaN;
        }
    }

    private double? ComputeBpmLocked()
    {
        if (_count < 2)
        {
            return null;
        }

        int oldestIdx = (_head - _count + _tapSeconds.Length) % _tapSeconds.Length;
        int newestIdx = (_head - 1 + _tapSeconds.Length) % _tapSeconds.Length;
        double spanSeconds = _tapSeconds[newestIdx] - _tapSeconds[oldestIdx];
        if (spanSeconds <= 1e-6)
        {
            return null;
        }

        double avgInterval = spanSeconds / (_count - 1);
        double bpm = 60.0 / avgInterval;
        return Math.Clamp(bpm, MinBpm, MaxBpm);
    }
}
