namespace VoidGuitar.Audio;

/// <summary>
/// Zero-allocation smoother for guitar tuner pitch readings:
/// 5-sample median filter rejects 1-2 frame pluck/decay glitch spikes,
/// followed by a slew-rate-limited adaptive EMA that glides smoothly during peg turns.
/// </summary>
public sealed class TunerPitchSmoother
{
    private const float MAX_STEP_CENTS_PER_FRAME = 7.5f;

    private float _w0;
    private float _w1;
    private float _w2;
    private float _w3;
    private float _w4;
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
        _w2 = _w3;
        _w3 = _w4;
        _w4 = cents;
        if (_count < 5)
        {
            _count++;
        }

        float median = _count switch
        {
            1 => _w4,
            2 => (_w3 + _w4) * 0.5f,
            3 => Median3(_w2, _w3, _w4),
            4 => Median4(_w1, _w2, _w3, _w4),
            _ => Median5(_w0, _w1, _w2, _w3, _w4)
        };

        if (!_hasSmoothed)
        {
            _smoothed = median;
            _hasSmoothed = true;
            return _smoothed;
        }

        float diff = median - _smoothed;
        float absDiff = Math.Abs(diff);
        float alpha = absDiff > 10f ? 0.45f : absDiff > 4f ? 0.30f : 0.18f;
        float step = Math.Clamp(diff * alpha, -MAX_STEP_CENTS_PER_FRAME, MAX_STEP_CENTS_PER_FRAME);
        _smoothed += step;
        return _smoothed;
    }

    public void Reset()
    {
        _w0 = _w1 = _w2 = _w3 = _w4 = 0f;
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

    private static float Median4(float a, float b, float c, float d)
    {
        if (a > b) (a, b) = (b, a);
        if (c > d) (c, d) = (d, c);
        if (a > c) (a, c) = (c, a);
        if (b > d) (b, d) = (d, b);
        return (b + c) * 0.5f;
    }

    private static float Median5(float a, float b, float c, float d, float e)
    {
        if (a > b) (a, b) = (b, a);
        if (c > d) (c, d) = (d, c);
        if (a > c) (a, c) = (c, a);
        if (b > d) (b, d) = (d, b);
        if (b > e) (b, e) = (e, b);
        if (b > c) (b, c) = (c, b);
        if (c > e) (c, e) = (e, c);
        return c;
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
