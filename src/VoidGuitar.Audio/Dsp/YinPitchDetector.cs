using System.Buffers;
using System.Numerics;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

/// <summary>
/// Monophonic pitch detection result produced by <see cref="YinPitchDetector"/>.
/// </summary>
public readonly record struct PitchDetectionResult
{
    public static PitchDetectionResult None => new(false, 0f, 0, "--", "--", 0f, 0f);

    public PitchDetectionResult(
        bool hasPitch,
        float frequencyHz,
        int midiNote,
        string noteName,
        string pitchClass,
        float centsOffset,
        float confidence)
    {
        HasPitch = hasPitch;
        FrequencyHz = frequencyHz;
        MidiNote = midiNote;
        NoteName = noteName;
        PitchClass = pitchClass;
        CentsOffset = centsOffset;
        Confidence = confidence;
    }

    public bool HasPitch { get; init; }
    public float FrequencyHz { get; init; }
    public int MidiNote { get; init; }
    public string NoteName { get; init; }
    public string PitchClass { get; init; }
    public float CentsOffset { get; init; }
    public float Confidence { get; init; }
}

/// <summary>
/// Allocation-free YIN monophonic pitch detector (45 Hz – 1200 Hz) using <see cref="Span{T}"/>,
/// <see cref="ArrayPool{T}.Shared"/>, and SIMD <see cref="Vector{T}"/> acceleration.
/// </summary>
public sealed class YinPitchDetector
{
    private readonly SignalLevelAnalyzer _levelAnalyzer = new();

    public YinPitchDetector(
        float minFrequencyHz = 45f,
        float maxFrequencyHz = 1200f,
        float yinThreshold = 0.15f,
        float noiseGateDb = -55f,
        int maxIntegrationWindow = 2048)
    {
        if (minFrequencyHz <= 0f || maxFrequencyHz <= minFrequencyHz)
        {
            throw new ArgumentOutOfRangeException(nameof(minFrequencyHz));
        }

        MinFrequencyHz = minFrequencyHz;
        MaxFrequencyHz = maxFrequencyHz;
        YinThreshold = Math.Clamp(yinThreshold, 0.01f, 0.5f);
        NoiseGateDb = noiseGateDb;
        MaxIntegrationWindow = Math.Max(256, maxIntegrationWindow);
    }

    public float MinFrequencyHz { get; set; }
    public float MaxFrequencyHz { get; set; }
    public float YinThreshold { get; set; }
    public float NoiseGateDb { get; set; }
    public int MaxIntegrationWindow { get; set; }

    /// <summary>
    /// Detects pitch within <paramref name="samples"/> (typically 2048 or 4096 samples) with zero heap allocations.
    /// </summary>
    public PitchDetectionResult Detect(ReadOnlySpan<float> samples, int sampleRate)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (samples.Length < 128)
        {
            return PitchDetectionResult.None;
        }

        SignalLevelMetrics level = _levelAnalyzer.Analyze(samples);
        if (level.RmsDb < NoiseGateDb)
        {
            return PitchDetectionResult.None;
        }

        int tauMin = Math.Max(2, (int)Math.Floor(sampleRate / MaxFrequencyHz));
        int tauMax = (int)Math.Ceiling(sampleRate / MinFrequencyHz);
        int maxLagAllowed = samples.Length - 256;
        if (tauMax >= maxLagAllowed)
        {
            tauMax = maxLagAllowed - 1;
        }

        if (tauMax <= tauMin + 2)
        {
            return PitchDetectionResult.None;
        }

        int integrationWindow = Math.Min(MaxIntegrationWindow, samples.Length - tauMax - 2);
        if (integrationWindow < 256)
        {
            return PitchDetectionResult.None;
        }

        int diffLength = tauMax + 2;
        float[] diffArr = ArrayPool<float>.Shared.Rent(diffLength);
        float[] cmndfArr = ArrayPool<float>.Shared.Rent(diffLength);

        try
        {
            Span<float> diff = diffArr.AsSpan(0, diffLength);
            Span<float> cmndf = cmndfArr.AsSpan(0, diffLength);

            // Step 1: Squared difference function accelerated with SIMD Vector<float>
            ComputeDifferenceFunction(samples, diff, integrationWindow, tauMax + 1);

            // Step 2: Cumulative mean normalized difference function (CMNDF)
            cmndf[0] = 1f;
            float runningSum = 0f;
            for (int tau = 1; tau <= tauMax + 1; tau++)
            {
                runningSum += diff[tau];
                cmndf[tau] = runningSum > 1e-12f ? diff[tau] * tau / runningSum : 1f;
            }

            // Step 3: Absolute threshold (first dip below YinThreshold, walked to local minimum)
            int tauEstimate = -1;
            for (int tau = tauMin; tau <= tauMax; tau++)
            {
                if (cmndf[tau] < YinThreshold)
                {
                    while (tau + 1 <= tauMax && cmndf[tau + 1] < cmndf[tau])
                    {
                        tau++;
                    }

                    tauEstimate = tau;
                    break;
                }
            }

            // Fallback to global minimum in [tauMin..tauMax] if nothing crossed threshold cleanly
            if (tauEstimate == -1)
            {
                float bestVal = float.MaxValue;
                int bestTau = -1;
                for (int tau = tauMin; tau <= tauMax; tau++)
                {
                    if (cmndf[tau] < bestVal)
                    {
                        bestVal = cmndf[tau];
                        bestTau = tau;
                    }
                }

                if (bestTau == -1 || bestVal > 0.45f)
                {
                    return PitchDetectionResult.None;
                }

                tauEstimate = bestTau;
            }

            // Step 3b: Decay harmonic guard — when a plucked guitar string decays, its 2nd or 3rd harmonic
            // can overtake the fundamental f0 and dip cmndf[T0/2] or cmndf[T0/3] below YinThreshold.
            // If cmndf[tauEstimate] still shows residual uncancelled fundamental energy (> 0.015) and
            // 2*tau or 3*tau reduces the raw squared difference by >58%, prefer the true fundamental period.
            if (cmndf[tauEstimate] > 0.015f)
            {
                float currentDiff = diff[tauEstimate];
                for (int mul = 2; mul <= 3; mul++)
                {
                    int centerTau = tauEstimate * mul;
                    if (centerTau > tauMax)
                    {
                        break;
                    }

                    int searchLo = Math.Max(tauMin, centerTau - 4);
                    int searchHi = Math.Min(tauMax, centerTau + 4);
                    int bestFundTau = centerTau;
                    float bestFundDiff = diff[centerTau];
                    for (int t = searchLo; t <= searchHi; t++)
                    {
                        if (diff[t] < bestFundDiff)
                        {
                            bestFundDiff = diff[t];
                            bestFundTau = t;
                        }
                    }

                    if (bestFundDiff < currentDiff * 0.42f && cmndf[bestFundTau] < 0.35f)
                    {
                        tauEstimate = bestFundTau;
                        break;
                    }
                }
            }

            float minCmndf = cmndf[tauEstimate];
            float confidence = Math.Clamp(1f - minCmndf, 0f, 1f);

            // Step 4: Parabolic interpolation on the unnormalized difference function around tauEstimate
            // (eliminates the 1/tau slope bias present in CMNDF and achieves sub-cent precision).
            float refinedTau = ParabolicInterpolate(diff, tauEstimate, tauMin, tauMax);
            if (refinedTau <= 0f)
            {
                return PitchDetectionResult.None;
            }

            float frequencyHz = sampleRate / refinedTau;
            if (frequencyHz < MinFrequencyHz || frequencyHz > MaxFrequencyHz)
            {
                return PitchDetectionResult.None;
            }

            (int midiNote, string noteName, string pitchClass, float cents) =
                GuitarNoteFrequencies.FrequencyToPitchInfo(frequencyHz);

            return new PitchDetectionResult(
                hasPitch: true,
                frequencyHz: frequencyHz,
                midiNote: midiNote,
                noteName: noteName,
                pitchClass: pitchClass,
                centsOffset: cents,
                confidence: confidence);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(diffArr);
            ArrayPool<float>.Shared.Return(cmndfArr);
        }
    }

    private static void ComputeDifferenceFunction(
        ReadOnlySpan<float> samples,
        Span<float> diff,
        int windowSize,
        int maxTau)
    {
        diff[0] = 0f;

        // Use O(N log N) FFT cross-correlation when window + maxTau fits cleanly in a power-of-2 FFT.
        int needed = windowSize + maxTau + 1;
        int fftSize = 1;
        while (fftSize < needed)
        {
            fftSize <<= 1;
        }

        if (fftSize <= 16384 && samples.Length >= windowSize + maxTau)
        {
            FftProcessor fft = FftProcessor.GetShared(fftSize);
            float[] prefixArr = ArrayPool<float>.Shared.Rent(windowSize + maxTau + 1);
            float[] corrArr = ArrayPool<float>.Shared.Rent(maxTau + 1);

            try
            {
                prefixArr[0] = 0f;
                double running = 0.0;
                int totalLen = windowSize + maxTau;
                for (int i = 0; i < totalLen; i++)
                {
                    float s = samples[i];
                    running += (double)s * s;
                    prefixArr[i + 1] = (float)running;
                }

                fft.ComputeCrossCorrelation(
                    samples[..windowSize],
                    samples[..totalLen],
                    corrArr.AsSpan(0, maxTau + 1),
                    maxTau);

                float e0 = prefixArr[windowSize];
                for (int tau = 1; tau <= maxTau; tau++)
                {
                    float eTau = prefixArr[windowSize + tau] - prefixArr[tau];
                    float d = e0 + eTau - 2f * corrArr[tau];
                    diff[tau] = d > 0f ? d : 0f;
                }

                return;
            }
            finally
            {
                ArrayPool<float>.Shared.Return(prefixArr);
                ArrayPool<float>.Shared.Return(corrArr);
            }
        }

        int simdWidth = Vector<float>.Count;
        int simdLimit = windowSize - (windowSize % simdWidth);

        for (int tau = 1; tau <= maxTau; tau++)
        {
            var sumVec = Vector<float>.Zero;
            int j = 0;

            for (; j < simdLimit; j += simdWidth)
            {
                var v0 = new Vector<float>(samples.Slice(j, simdWidth));
                var v1 = new Vector<float>(samples.Slice(j + tau, simdWidth));
                var delta = v0 - v1;
                sumVec += delta * delta;
            }

            float sum = Vector.Sum(sumVec);
            for (; j < windowSize; j++)
            {
                float d = samples[j] - samples[j + tau];
                sum += d * d;
            }

            diff[tau] = sum;
        }
    }

    private static float ParabolicInterpolate(Span<float> values, int tau, int minTau, int maxTau)
    {
        if (tau <= minTau || tau >= maxTau)
        {
            return tau;
        }

        double s0 = values[tau - 1];
        double s1 = values[tau];
        double s2 = values[tau + 1];

        double denom = 2.0 * (2.0 * s1 - s2 - s0);
        if (Math.Abs(denom) < 1e-12)
        {
            return tau;
        }

        double shift = (s2 - s0) / denom;
        shift = Math.Clamp(shift, -0.5, 0.5);
        return (float)(tau + shift);
    }
}
