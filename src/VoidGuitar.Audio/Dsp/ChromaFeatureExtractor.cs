using System.Buffers;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

/// <summary>
/// Diagnostic output of <see cref="ChromaFeatureExtractor"/> alongside the 12-bin chroma vector.
/// </summary>
public readonly record struct ChromaAnalysisResult(
    int DetectedBassPitchClass,
    float BassConfidence,
    float PeakSnr,
    float SpectralClarity,
    float RmsDb,
    bool HasSignal);

/// <summary>
/// Extracts a 12-bin Pitch Class Profile (C..B) from audio samples using Hann-windowed FFT (4096/8192),
/// logarithmic magnitude compression, spectral noise-floor subtraction, and 2nd/3rd bass harmonic suppression.
/// Zero heap allocations in the hot processing path.
/// </summary>
public sealed class ChromaFeatureExtractor
{
    private readonly FftProcessor _fft;
    private readonly SignalLevelAnalyzer _levelAnalyzer = new();

    public ChromaFeatureExtractor(int fftSize = 8192)
    {
        if (fftSize is not (4096 or 8192 or 2048 or 16384))
        {
            throw new ArgumentOutOfRangeException(nameof(fftSize), "Recommended FFT sizes are 4096 or 8192.");
        }

        _fft = FftProcessor.GetShared(fftSize);
    }

    public int FftSize => _fft.FftSize;
    public int SpectrumLength => _fft.SpectrumLength;

    public float MinFrequencyHz { get; set; } = 70f;
    public float MaxFrequencyHz { get; set; } = 1400f;
    public float LogCompressionGamma { get; set; } = 45f;
    public float NoiseFloorMultiplier { get; set; } = 1.6f;
    public float SecondHarmonicSuppression { get; set; } = 0.50f;
    public float ThirdHarmonicSuppression { get; set; } = 0.45f;
    public float NoiseGateDb { get; set; } = -55f;

    /// <summary>
    /// Extracts L2-normalized 12-bin chroma vector (index 0 = C .. 11 = B) and optional FFT magnitudes.
    /// Zero heap allocations.
    /// </summary>
    public ChromaAnalysisResult Extract(
        ReadOnlySpan<float> samples,
        int sampleRate,
        Span<float> chromaOut,
        Span<float> spectrumOut = default)
    {
        if (chromaOut.Length < 12)
        {
            throw new ArgumentException("Chroma output span must have length >= 12.", nameof(chromaOut));
        }

        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        chromaOut[..12].Clear();

        SignalLevelMetrics level = _levelAnalyzer.Analyze(samples);
        if (samples.Length < 512 || level.RmsDb < NoiseGateDb)
        {
            if (!spectrumOut.IsEmpty)
            {
                spectrumOut.Clear();
            }

            return new ChromaAnalysisResult(-1, 0f, 0f, 0f, level.RmsDb, false);
        }

        float[] magArr = ArrayPool<float>.Shared.Rent(_fft.SpectrumLength);
        float[] cleanArr = ArrayPool<float>.Shared.Rent(_fft.SpectrumLength);
        float[] scratchSort = ArrayPool<float>.Shared.Rent(_fft.SpectrumLength);

        try
        {
            Span<float> mag = magArr.AsSpan(0, _fft.SpectrumLength);
            Span<float> clean = cleanArr.AsSpan(0, _fft.SpectrumLength);

            _fft.ComputeMagnitudeSpectrum(samples, mag, applyHannWindow: true);
            if (!spectrumOut.IsEmpty)
            {
                int copyLen = Math.Min(spectrumOut.Length, mag.Length);
                mag[..copyLen].CopyTo(spectrumOut[..copyLen]);
            }

            int minBin = Math.Max(1, (int)Math.Floor(MinFrequencyHz * _fft.FftSize / sampleRate));
            int maxBin = Math.Min(_fft.SpectrumLength - 2, (int)Math.Ceiling(MaxFrequencyHz * _fft.FftSize / sampleRate));
            int bandCount = maxBin - minBin + 1;
            if (bandCount <= 4)
            {
                return new ChromaAnalysisResult(-1, 0f, 0f, 0f, level.RmsDb, false);
            }

            // Estimate broadband noise floor across guitar band via median/lower-percentile magnitude.
            Span<float> bandCopy = scratchSort.AsSpan(0, bandCount);
            mag.Slice(minBin, bandCount).CopyTo(bandCopy);
            bandCopy.Sort();

            float noiseMedian = bandCopy[(int)(bandCount * 0.45f)];
            float topPeak = bandCopy[bandCount - 1];
            float peakSnr = topPeak / Math.Max(1e-6f, noiseMedian);

            clean.Clear();
            float noiseSubtract = noiseMedian * NoiseFloorMultiplier;
            for (int k = minBin; k <= maxBin; k++)
            {
                float v = mag[k] - noiseSubtract;
                clean[k] = v > 0f ? v : 0f;
            }

            // 2nd and 3rd bass harmonic suppression (70 Hz - 210 Hz fundamentals)
            // and lowest-prominent-fundamental bass pitch class detection.
            int bassMinBin = Math.Max(minBin, (int)Math.Floor(70.0 * _fft.FftSize / sampleRate));
            int bassMaxBin = Math.Min(maxBin, (int)Math.Ceiling(210.0 * _fft.FftSize / sampleRate));

            float maxBassPeak = 0f;
            for (int k = bassMinBin; k <= bassMaxBin; k++)
            {
                float m = clean[k];
                if (m > maxBassPeak && m >= clean[k - 1] && m >= clean[k + 1])
                {
                    maxBassPeak = m;
                }
            }

            Span<float> bassPitchScores = stackalloc float[12];
            bassPitchScores.Clear();
            int lowestProminentBassPc = -1;
            float lowestProminentBassStrength = 0f;

            for (int k = bassMinBin; k <= bassMaxBin; k++)
            {
                float m = clean[k];
                if (m <= 0f)
                {
                    continue;
                }

                bool isPeak = m >= clean[k - 1] && m >= clean[k + 1] && m >= topPeak * 0.08f;
                if (isPeak)
                {
                    SuppressHarmonicRegion(clean, k * 2, m * SecondHarmonicSuppression, maxBin);
                    SuppressHarmonicRegion(clean, k * 3, m * ThirdHarmonicSuppression, maxBin);

                    double peakBin = k;
                    float mPrev = mag[k - 1];
                    float mCurr = mag[k];
                    float mNext = mag[k + 1];
                    double denom = 2.0 * mCurr - mPrev - mNext;
                    if (denom > 1e-9)
                    {
                        double shift = 0.5 * (mPrev - mNext) / denom;
                        peakBin += Math.Clamp(shift, -0.5, 0.5);
                    }

                    double freq = peakBin * sampleRate / _fft.FftSize;
                    double midi = GuitarNoteFrequencies.FrequencyToMidi(freq);
                    int nearestMidi = (int)Math.Round(midi);
                    double dev = Math.Abs(midi - nearestMidi);
                    if (dev <= 0.45)
                    {
                        int pc = ((nearestMidi % 12) + 12) % 12;
                        float devW = MathF.Exp(-0.5f * (float)(dev / 0.25) * (float)(dev / 0.25));
                        float strength = (m + 0.35f * (clean[k - 1] + clean[k + 1])) * devW;
                        bassPitchScores[pc] += strength;

                        if (lowestProminentBassPc < 0 && m >= maxBassPeak * 0.40f)
                        {
                            lowestProminentBassPc = pc;
                            lowestProminentBassStrength = m / Math.Max(1e-6f, maxBassPeak);
                        }
                    }
                }
            }

            int bestBassPc = lowestProminentBassPc;
            float sumBassScore = 0f;
            float bestBassScore = 0f;
            for (int pc = 0; pc < 12; pc++)
            {
                float s = bassPitchScores[pc];
                sumBassScore += s;
                if (s > bestBassScore)
                {
                    bestBassScore = s;
                }
            }

            if (bestBassPc < 0)
            {
                for (int pc = 0; pc < 12; pc++)
                {
                    if (bassPitchScores[pc] == bestBassScore && bestBassScore > 0f)
                    {
                        bestBassPc = pc;
                        break;
                    }
                }
            }

            float bassConfidence = bestBassPc >= 0
                ? Math.Clamp(Math.Max(lowestProminentBassStrength, sumBassScore > 1e-6f ? bassPitchScores[bestBassPc] / sumBassScore : 0f), 0f, 1f)
                : 0f;

            // Log-weighted pitch class accumulation.
            // In low octaves when bin spacing > 7 Hz (e.g. 4096 FFT at 48 kHz), 1 semitone is < 1 bin;
            // use parabolic peak interpolation on mag to map low fundamentals (e.g. F2=87.3Hz) cleanly without leaking into E2/F#2.
            double binHz = (double)sampleRate / _fft.FftSize;
            int lowInterpCutoffBin = binHz > 7.0 ? Math.Min(maxBin, (int)Math.Ceiling(165.0 / binHz)) : minBin - 1;

            for (int k = minBin; k <= maxBin; k++)
            {
                float c = clean[k];
                if (c <= 0f)
                {
                    continue;
                }

                double freq;
                float weightEnergy = c;

                if (k <= lowInterpCutoffBin)
                {
                    if (!(mag[k] >= mag[k - 1] && mag[k] >= mag[k + 1]))
                    {
                        continue;
                    }

                    double peakBin = k;
                    float mPrev = mag[k - 1];
                    float mCurr = mag[k];
                    float mNext = mag[k + 1];
                    double denom = 2.0 * mCurr - mPrev - mNext;
                    if (denom > 1e-9)
                    {
                        peakBin += Math.Clamp(0.5 * (mPrev - mNext) / denom, -0.5, 0.5);
                    }

                    freq = peakBin * binHz;
                    weightEnergy = c + 0.35f * (clean[k - 1] + clean[k + 1]);
                }
                else
                {
                    freq = k * binHz;
                }

                double exactMidi = GuitarNoteFrequencies.FrequencyToMidi(freq);
                int nearestMidi = (int)Math.Round(exactMidi);
                double dev = Math.Abs(exactMidi - nearestMidi);
                if (dev > 0.45)
                {
                    continue;
                }

                float devWeight = MathF.Exp(-0.5f * (float)(dev / 0.22) * (float)(dev / 0.22));
                float logWeighted = MathF.Log(1f + LogCompressionGamma * weightEnergy);
                int pc = ((nearestMidi % 12) + 12) % 12;
                chromaOut[pc] += logWeighted * devWeight;
            }

            float normSq = 0f;
            float sumL1 = 0f;
            for (int pc = 0; pc < 12; pc++)
            {
                float v = chromaOut[pc];
                normSq += v * v;
                sumL1 += v;
            }

            if (normSq <= 1e-10f)
            {
                return new ChromaAnalysisResult(-1, 0f, peakSnr, 0f, level.RmsDb, false);
            }

            float invNorm = 1f / MathF.Sqrt(normSq);
            float maxBinVal = 0f;
            for (int pc = 0; pc < 12; pc++)
            {
                chromaOut[pc] *= invNorm;
                if (chromaOut[pc] > maxBinVal)
                {
                    maxBinVal = chromaOut[pc];
                }
            }

            // Compute spectral clarity from peak SNR and chroma concentration (top-4 energy vs total L1)
            float snrScore = Math.Clamp((peakSnr - 2.5f) / 10.0f, 0f, 1f);
            float concentrationScore = ComputeTopKConcentration(chromaOut[..12], k: 4, sumL1 * invNorm);
            float clarity = Math.Clamp(0.65f * snrScore + 0.35f * concentrationScore, 0f, 1f);

            return new ChromaAnalysisResult(
                bestBassPc,
                bassConfidence,
                peakSnr,
                clarity,
                level.RmsDb,
                true);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(magArr);
            ArrayPool<float>.Shared.Return(cleanArr);
            ArrayPool<float>.Shared.Return(scratchSort);
        }
    }

    private static void SuppressHarmonicRegion(Span<float> clean, int centerBin, float subtractAmount, int maxBin)
    {
        if (centerBin > maxBin || subtractAmount <= 0f)
        {
            return;
        }

        int start = Math.Max(1, centerBin - 1);
        int end = Math.Min(maxBin, centerBin + 1);
        for (int b = start; b <= end; b++)
        {
            float weight = b == centerBin ? 1.0f : 0.55f;
            float reduced = clean[b] - subtractAmount * weight;
            // Preserve at least 25% of strong actual upper strings while removing excessive bass harmonic dominance.
            clean[b] = Math.Max(clean[b] * 0.25f, reduced);
        }
    }

    private static float ComputeTopKConcentration(ReadOnlySpan<float> normalizedChroma, int k, float totalL1)
    {
        if (totalL1 <= 1e-6f)
        {
            return 0f;
        }

        Span<float> sorted = stackalloc float[12];
        normalizedChroma.CopyTo(sorted);
        sorted.Sort();

        float topSum = 0f;
        for (int i = 11; i >= Math.Max(0, 12 - k); i--)
        {
            topSum += sorted[i];
        }

        float ratio = topSum / totalL1; // uniform = k/12 = 0.333, pure triad/tetrad ~= 0.85-1.0
        return Math.Clamp((ratio - 0.36f) / 0.50f, 0f, 1f);
    }
}
