namespace VoidGuitar.Audio;

/// <summary>
/// Deterministic 6-string guitar synthesizer using additive harmonics (1..6), ADSR envelope,
/// strum stagger for chords, and optional white/Gaussian noise floor.
/// </summary>
public sealed class GuitarSignalSynthesizer
{
    public float[] SynthesizeNote(
        double frequencyHz,
        double durationSeconds,
        double amplitude = 0.8,
        GuitarSynthOptions? options = null)
    {
        GuitarSynthOptions opts = options ?? GuitarSynthOptions.Default;
        int sampleCount = ComputeSampleCount(durationSeconds, opts.SampleRate);
        float[] buffer = new float[sampleCount];
        SynthesizeNote(buffer, frequencyHz, amplitude, opts);
        return buffer;
    }

    public void SynthesizeNote(
        Span<float> destination,
        double frequencyHz,
        double amplitude = 0.8,
        GuitarSynthOptions? options = null)
    {
        if (frequencyHz <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(frequencyHz));
        }

        GuitarSynthOptions opts = options ?? GuitarSynthOptions.Default;
        destination.Clear();
        AddStringSignal(destination, frequencyHz, startSample: 0, amplitude, opts);
        AddNoiseAndClamp(destination, opts);
    }

    public float[] SynthesizeMidiNote(
        int midiNote,
        double durationSeconds,
        double amplitude = 0.8,
        GuitarSynthOptions? options = null)
    {
        double frequencyHz = GuitarNoteFrequencies.MidiToFrequency(midiNote);
        return SynthesizeNote(frequencyHz, durationSeconds, amplitude, options);
    }

    public float[] SynthesizeChord(
        string chordName,
        double durationSeconds,
        double amplitude = 0.8,
        GuitarSynthOptions? options = null,
        int capoFret = 0)
    {
        ReadOnlySpan<int> frets = GuitarChordPresets.GetFrets(chordName);
        return SynthesizeChord(frets, durationSeconds, amplitude, options, capoFret);
    }

    public float[] SynthesizeChord(
        ReadOnlySpan<int> fretsLowEToHighE,
        double durationSeconds,
        double amplitude = 0.8,
        GuitarSynthOptions? options = null,
        int capoFret = 0)
    {
        if (fretsLowEToHighE.Length != 6)
        {
            throw new ArgumentException("Chord voicing must specify exactly 6 strings (E2..E4).", nameof(fretsLowEToHighE));
        }

        Span<double> frequencies = stackalloc double[6];
        int activeCount = 0;
        for (int s = 0; s < 6; s++)
        {
            int fret = fretsLowEToHighE[s];
            if (fret >= 0)
            {
                frequencies[activeCount++] = GuitarNoteFrequencies.FretToFrequency(s, fret, capoFret);
            }
        }

        return SynthesizeFrequencies(frequencies[..activeCount], durationSeconds, amplitude, options);
    }

    public float[] SynthesizeFrequencies(
        ReadOnlySpan<double> frequenciesHz,
        double durationSeconds,
        double amplitude = 0.8,
        GuitarSynthOptions? options = null)
    {
        GuitarSynthOptions opts = options ?? GuitarSynthOptions.Default;
        int sampleCount = ComputeSampleCount(durationSeconds, opts.SampleRate);
        float[] buffer = new float[sampleCount];
        SynthesizeFrequencies(buffer, frequenciesHz, amplitude, opts);
        return buffer;
    }

    public void SynthesizeFrequencies(
        Span<float> destination,
        ReadOnlySpan<double> frequenciesHz,
        double amplitude = 0.8,
        GuitarSynthOptions? options = null)
    {
        GuitarSynthOptions opts = options ?? GuitarSynthOptions.Default;
        destination.Clear();

        if (frequenciesHz.IsEmpty)
        {
            AddNoiseAndClamp(destination, opts);
            return;
        }

        double perStringGain = amplitude / Math.Sqrt(frequenciesHz.Length);
        double staggerSamples = Math.Max(0.0, opts.StrumStaggerMs) * opts.SampleRate / 1000.0;

        for (int i = 0; i < frequenciesHz.Length; i++)
        {
            double freq = frequenciesHz[i];
            if (freq <= 0.0)
            {
                continue;
            }

            int startSample = (int)Math.Round(i * staggerSamples);
            AddStringSignal(destination, freq, startSample, perStringGain, opts);
        }

        AddNoiseAndClamp(destination, opts);
    }

    private static int ComputeSampleCount(double durationSeconds, int sampleRate)
    {
        if (durationSeconds <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        }

        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        return Math.Max(1, (int)Math.Round(durationSeconds * sampleRate));
    }

    private static void AddStringSignal(
        Span<float> destination,
        double frequencyHz,
        int startSample,
        double amplitude,
        GuitarSynthOptions opts)
    {
        if (startSample >= destination.Length || amplitude <= 0.0)
        {
            return;
        }

        int sampleRate = opts.SampleRate;
        int activeLength = destination.Length - startSample;

        float[] weights = opts.HarmonicWeights;
        int harmonicCount = Math.Min(6, weights.Length);
        if (harmonicCount == 0)
        {
            return;
        }

        double weightSum = 0.0;
        for (int h = 0; h < harmonicCount; h++)
        {
            weightSum += Math.Abs(weights[h]);
        }

        if (weightSum <= 0.0)
        {
            return;
        }

        double attackSec = Math.Max(0.0005, opts.AttackMs / 1000.0);
        double decaySec = Math.Max(0.001, opts.DecayMs / 1000.0);
        double releaseSec = Math.Max(0.001, opts.ReleaseMs / 1000.0);
        double sustainLevel = Math.Clamp(opts.SustainLevel, 0.0, 1.0);
        double totalActiveSec = (double)activeLength / sampleRate;
        double releaseStartSec = Math.Max(0.0, totalActiveSec - releaseSec);
        double nyquist = sampleRate * 0.48;

        for (int i = 0; i < activeLength; i++)
        {
            double t = (double)i / sampleRate;

            double adsr;
            if (t < attackSec)
            {
                adsr = t / attackSec;
            }
            else if (t < attackSec + decaySec)
            {
                double decayProgress = (t - attackSec) / decaySec;
                adsr = 1.0 - (1.0 - sustainLevel) * decayProgress;
            }
            else
            {
                adsr = sustainLevel;
            }

            if (t >= releaseStartSec && totalActiveSec > releaseStartSec)
            {
                double releaseProgress = (t - releaseStartSec) / (totalActiveSec - releaseStartSec);
                adsr *= Math.Max(0.0, 1.0 - releaseProgress);
            }

            double sampleValue = 0.0;
            for (int h = 0; h < harmonicCount; h++)
            {
                double harmonicFreq = frequencyHz * (h + 1);
                if (harmonicFreq >= nyquist)
                {
                    break;
                }

                double harmonicDamping = Math.Exp(-t * opts.StringDampingRate * (1.0 + opts.HarmonicDampingSlope * h));
                double phase = 2.0 * Math.PI * harmonicFreq * t;
                sampleValue += weights[h] * harmonicDamping * Math.Sin(phase);
            }

            destination[startSample + i] += (float)(amplitude * adsr * (sampleValue / weightSum));
        }
    }

    private static void AddNoiseAndClamp(Span<float> buffer, GuitarSynthOptions opts)
    {
        float noiseLevel = opts.NoiseLevel;
        if (noiseLevel > 0f)
        {
            var rng = new Random(opts.Seed);
            if (opts.UseGaussianNoise)
            {
                for (int i = 0; i < buffer.Length; i += 2)
                {
                    double u1 = Math.Max(1e-12, 1.0 - rng.NextDouble());
                    double u2 = 1.0 - rng.NextDouble();
                    double radius = Math.Sqrt(-2.0 * Math.Log(u1));
                    double theta = 2.0 * Math.PI * u2;

                    float n1 = (float)(radius * Math.Cos(theta)) * noiseLevel;
                    buffer[i] += n1;

                    if (i + 1 < buffer.Length)
                    {
                        float n2 = (float)(radius * Math.Sin(theta)) * noiseLevel;
                        buffer[i + 1] += n2;
                    }
                }
            }
            else
            {
                for (int i = 0; i < buffer.Length; i++)
                {
                    float white = (float)(rng.NextDouble() * 2.0 - 1.0) * noiseLevel;
                    buffer[i] += white;
                }
            }
        }

        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] = Math.Clamp(buffer[i], -1.0f, 1.0f);
        }
    }
}
