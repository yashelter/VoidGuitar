namespace VoidGuitar.Audio;

/// <summary>
/// Zero-allocation smoother for guitar tuner pitch readings:
/// 3-sample median filter rejects single-frame pluck attack spikes,
/// followed by an adaptive EMA that responds fast to large peg turns
/// and settles smoothly near the target pitch.
/// </summary>
public sealed class TunerPitchSmoother
{
    private float _w0;
    private float _w1;
    private float _w2;
    private int _count;
    private float _smoothed;
    private bool _hasSmoothed;

    public float CurrentCents => _smoothed;
    public bool HasValue => _hasSmoothed;

    public float Push(float cents)
    {
        if (!float.IsFinite(cents))
        {
            return _smoothed;
        }

        _w0 = _w1;
        _w1 = _w2;
        _w2 = cents;
        if (_count < 3)
        {
            _count++;
        }

        float median = _count switch
        {
            1 => _w2,
            2 => (_w1 + _w2) * 0.5f,
            _ => Median3(_w0, _w1, _w2)
        };

        if (!_hasSmoothed)
        {
            _smoothed = median;
            _hasSmoothed = true;
            return _smoothed;
        }

        float delta = Math.Abs(median - _smoothed);
        // Median3 already strips single-frame pluck spikes, so EMA can track peg turns and quiet plucks briskly.
        float alpha = delta > 12f ? 0.72f : delta > 4f ? 0.48f : 0.30f;
        _smoothed += (median - _smoothed) * alpha;
        return _smoothed;
    }

    public void Reset()
    {
        _w0 = _w1 = _w2 = 0f;
        _count = 0;
        _smoothed = 0f;
        _hasSmoothed = false;
    }

    private static float Median3(float a, float b, float c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        return b;
    }
}

/// <summary>
/// Fixed-capacity zero-allocation ring buffer storing recent pitch deviations (in cents)
/// for rendering the scrolling tuner pitch history ribbon.
/// </summary>
public sealed class TunerPitchHistoryBuffer
{
    private readonly float[] _buffer;
    private int _head;
    private int _count;

    public TunerPitchHistoryBuffer(int capacity = 128)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 4);
        _buffer = new float[capacity];
    }

    public int Capacity => _buffer.Length;
    public int Count => _count;

    public void Push(float cents)
    {
        if (!float.IsFinite(cents))
        {
            return;
        }

        _head = (_head + 1) % _buffer.Length;
        _buffer[_head] = Math.Clamp(cents, -50f, 50f);
        if (_count < _buffer.Length)
        {
            _count++;
        }
    }

    public void Clear()
    {
        Array.Clear(_buffer);
        _head = 0;
        _count = 0;
    }

    /// <summary>
    /// Copies samples from newest (index 0) to oldest into <paramref name="destination"/>.
    /// </summary>
    public int CopyNewestFirst(Span<float> destination)
    {
        int toCopy = Math.Min(_count, destination.Length);
        for (int i = 0; i < toCopy; i++)
        {
            int idx = _head - i;
            if (idx < 0)
            {
                idx += _buffer.Length;
            }

            destination[i] = _buffer[idx];
        }

        return toCopy;
    }
}
