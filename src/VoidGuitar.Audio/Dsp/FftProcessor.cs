using System.Buffers;
using System.Collections.Concurrent;

namespace VoidGuitar.Audio;

/// <summary>
/// Fast radix-2 Cooley-Tukey FFT processor with precomputed Hann window and twiddle tables.
/// Uses <see cref="ArrayPool{T}.Shared"/> internally so spectral analysis performs zero heap allocations per frame.
/// </summary>
public sealed class FftProcessor
{
    private static readonly ConcurrentDictionary<int, FftProcessor> SharedCache = new();

    private readonly float[] _hannWindow;
    private readonly int[] _bitReverse;
    private readonly float[] _cosTable;
    private readonly float[] _sinTable;

    public FftProcessor(int fftSize = 4096)
    {
        if (fftSize < 16 || (fftSize & (fftSize - 1)) != 0)
        {
            throw new ArgumentException("FFT size must be a power of 2 >= 16.", nameof(fftSize));
        }

        FftSize = fftSize;
        int logN = BitOperationsLog2(fftSize);
        _hannWindow = new float[fftSize];
        _bitReverse = new int[fftSize];
        _cosTable = new float[fftSize / 2];
        _sinTable = new float[fftSize / 2];

        for (int i = 0; i < fftSize; i++)
        {
            _hannWindow[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (fftSize - 1)));
            _bitReverse[i] = ReverseBits(i, logN);
        }

        for (int k = 0; k < fftSize / 2; k++)
        {
            float angle = -2f * MathF.PI * k / fftSize;
            _cosTable[k] = MathF.Cos(angle);
            _sinTable[k] = MathF.Sin(angle);
        }
    }

    public int FftSize { get; }
    public int SpectrumLength => FftSize / 2 + 1;

    public static FftProcessor GetShared(int fftSize)
        => SharedCache.GetOrAdd(fftSize, static size => new FftProcessor(size));

    /// <summary>
    /// Computes single-sided magnitude spectrum (length >= <see cref="SpectrumLength"/>)
    /// from <paramref name="timeDomainSamples"/> with zero heap allocations.
    /// </summary>
    public void ComputeMagnitudeSpectrum(
        ReadOnlySpan<float> timeDomainSamples,
        Span<float> magnitudesOut,
        bool applyHannWindow = true)
    {
        if (magnitudesOut.Length < SpectrumLength)
        {
            throw new ArgumentException($"Destination span must have length >= {SpectrumLength}.", nameof(magnitudesOut));
        }

        float[] real = ArrayPool<float>.Shared.Rent(FftSize);
        float[] imag = ArrayPool<float>.Shared.Rent(FftSize);

        try
        {
            ForwardCore(timeDomainSamples, real, imag, applyHannWindow);

            int activeLength = Math.Clamp(timeDomainSamples.Length, 1, FftSize);
            float scale = applyHannWindow ? 4f / activeLength : 2f / FftSize;
            magnitudesOut[0] = MathF.Sqrt(real[0] * real[0] + imag[0] * imag[0]) * (scale * 0.5f);

            int half = FftSize / 2;
            for (int k = 1; k < half; k++)
            {
                float re = real[k];
                float im = imag[k];
                magnitudesOut[k] = MathF.Sqrt(re * re + im * im) * scale;
            }

            magnitudesOut[half] = MathF.Sqrt(real[half] * real[half] + imag[half] * imag[half]) * (scale * 0.5f);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(real);
            ArrayPool<float>.Shared.Return(imag);
        }
    }

    /// <summary>
    /// Computes single-sided power spectrum (squared magnitudes) with zero heap allocations.
    /// </summary>
    public void ComputePowerSpectrum(
        ReadOnlySpan<float> timeDomainSamples,
        Span<float> powerOut,
        bool applyHannWindow = true)
    {
        ComputeMagnitudeSpectrum(timeDomainSamples, powerOut, applyHannWindow);
        for (int i = 0; i < SpectrumLength; i++)
        {
            float m = powerOut[i];
            powerOut[i] = m * m;
        }
    }

    /// <summary>
    /// Computes linear cross-correlation <c>r[tau] = sum_j a[j] * b[j + tau]</c> for <c>tau in 0..maxLag</c>
    /// using a single packed real-to-complex FFT + inverse FFT with zero heap allocations.
    /// Caller must ensure <c>a.Length + maxLag &lt;= FftSize</c> and <c>b.Length &lt;= FftSize</c>.
    /// </summary>
    public void ComputeCrossCorrelation(
        ReadOnlySpan<float> a,
        ReadOnlySpan<float> b,
        Span<float> correlationOut,
        int maxLag)
    {
        if (a.Length + maxLag > FftSize || b.Length > FftSize)
        {
            throw new ArgumentException("Input lengths + maxLag must fit within FftSize to avoid circular wrap-around.");
        }

        if (correlationOut.Length <= maxLag)
        {
            throw new ArgumentException("Destination span must have length > maxLag.", nameof(correlationOut));
        }

        int n = FftSize;
        float[] real = ArrayPool<float>.Shared.Rent(n);
        float[] imag = ArrayPool<float>.Shared.Rent(n);
        float[] specRe = ArrayPool<float>.Shared.Rent(n);
        float[] specIm = ArrayPool<float>.Shared.Rent(n);

        try
        {
            Array.Clear(real, 0, n);
            Array.Clear(imag, 0, n);

            for (int i = 0; i < a.Length; i++)
            {
                real[_bitReverse[i]] = a[i];
            }

            for (int i = 0; i < b.Length; i++)
            {
                imag[_bitReverse[i]] = b[i];
            }

            RunButterflies(real, imag);

            // Unpack A[k] and B[k] from Z[k] = FFT(a + i*b), then form conj(conj(A[k]) * B[k]) for IFFT via Forward FFT.
            int half = n >> 1;
            specRe[0] = real[0] * imag[0];
            specIm[0] = 0f;

            specRe[half] = real[half] * imag[half];
            specIm[half] = 0f;

            for (int k = 1; k < half; k++)
            {
                int nk = n - k;
                float zkRe = real[k];
                float zkIm = imag[k];
                float znkRe = real[nk];
                float znkIm = imag[nk];

                float aRe = 0.5f * (zkRe + znkRe);
                float aIm = 0.5f * (zkIm - znkIm);
                float bRe = 0.5f * (zkIm + znkIm);
                float bIm = -0.5f * (zkRe - znkRe);

                // C[k] = conj(A) * B = (aRe*bRe + aIm*bIm) + i*(aRe*bIm - aIm*bRe)
                // Conj(C[k]) for forward-FFT IFFT trick: negate imaginary part
                float cRe = aRe * bRe + aIm * bIm;
                float cImNeg = aIm * bRe - aRe * bIm;

                specRe[k] = cRe;
                specIm[k] = cImNeg;
                specRe[nk] = cRe;
                specIm[nk] = -cImNeg;
            }

            // Inverse FFT via bit-reversal of conjugated spectrum + RunButterflies
            for (int i = 0; i < n; i++)
            {
                int br = _bitReverse[i];
                real[br] = specRe[i];
                imag[br] = specIm[i];
            }

            RunButterflies(real, imag);

            float invN = 1f / n;
            for (int tau = 0; tau <= maxLag; tau++)
            {
                correlationOut[tau] = real[tau] * invN;
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(real);
            ArrayPool<float>.Shared.Return(imag);
            ArrayPool<float>.Shared.Return(specRe);
            ArrayPool<float>.Shared.Return(specIm);
        }
    }

    private void ForwardCore(
        ReadOnlySpan<float> input,
        float[] real,
        float[] imag,
        bool applyHannWindow)
    {
        int n = FftSize;
        int copyLen = Math.Min(input.Length, n);

        // Permute into bit-reversed order during load to avoid an extra pass.
        Array.Clear(real, 0, n);
        Array.Clear(imag, 0, n);

        if (applyHannWindow)
        {
            for (int i = 0; i < copyLen; i++)
            {
                float weight = copyLen == n ? _hannWindow[i]
                    : 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / Math.Max(1, copyLen - 1)));
                real[_bitReverse[i]] = input[i] * weight;
            }
        }
        else
        {
            for (int i = 0; i < copyLen; i++)
            {
                real[_bitReverse[i]] = input[i];
            }
        }

        RunButterflies(real, imag);
    }

    private void RunButterflies(float[] real, float[] imag)
    {
        int n = FftSize;
        for (int size = 2; size <= n; size <<= 1)
        {
            int halfSize = size >> 1;
            int tableStep = n / size;

            for (int i = 0; i < n; i += size)
            {
                int k = 0;
                for (int j = i; j < i + halfSize; j++)
                {
                    int l = j + halfSize;
                    float cos = _cosTable[k];
                    float sin = _sinTable[k];

                    float rl = real[l];
                    float il = imag[l];

                    float tRe = rl * cos - il * sin;
                    float tIm = rl * sin + il * cos;

                    float rj = real[j];
                    float ij = imag[j];

                    real[l] = rj - tRe;
                    imag[l] = ij - tIm;
                    real[j] = rj + tRe;
                    imag[j] = ij + tIm;

                    k += tableStep;
                }
            }
        }
    }

    private static int BitOperationsLog2(int value)
    {
        int log = 0;
        while ((value >>= 1) > 0)
        {
            log++;
        }

        return log;
    }

    private static int ReverseBits(int value, int bitCount)
    {
        int result = 0;
        for (int i = 0; i < bitCount; i++)
        {
            result = (result << 1) | (value & 1);
            value >>= 1;
        }

        return result;
    }
}
