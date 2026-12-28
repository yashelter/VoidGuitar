using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

/// <summary>
/// Karplus-Strong plucked string synthesizer implementing <see cref="IAudioOutputSource"/>
/// for real-time chord and exercise audio previews, plus synchronous PCM rendering.
/// Pre-allocates voice delay lines so <see cref="RenderSamples"/> performs zero heap allocations.
/// </summary>
public sealed class ChordPreviewSynthesizer : IAudioOutputSource
{
    private const int INITIAL_VOICES = 12;
    private const int MAX_CHIME_VOICES = 8;
    private const double ATTACK_SECONDS = 0.003;
    private const double RELEASE_SECONDS = 0.045;
    private const int MaxDelayLineLength = 2048; // Supports down to ~47 Hz even at 96 kHz

    private sealed class StringVoice
    {
        public readonly float[] DelayLine = new float[MaxDelayLineLength];
        public bool Active;
        public long StartSample;
        public long EndSample;
        public int DelayLength;
        public int WriteIndex;
        public int RenderedSamples;
        public float AllPassCoeff;
        public float AllPassPrevIn;
        public float AllPassPrevOut;
        public float PrevSample;
        public float Damping;
        public float Gain;
    }

    private struct ChimeVoice
    {
        public bool Active;
        public long StartSample;
        public long EndSample;
        public int AttackSamples;
        public int ReleaseSamples;
        public int RenderedSamples;
        public double PhasorRe;
        public double PhasorIm;
        public double StepCos;
        public double StepSin;
        public float Env1;
        public float Env2;
        public float Env3;
        public float Decay1;
        public float Decay2;
        public float Decay3;
        public float Gain;
    }

    private StringVoice[] _voices = new StringVoice[INITIAL_VOICES];
    private readonly ChimeVoice[] _chimeVoices = new ChimeVoice[MAX_CHIME_VOICES];
    private readonly Lock _sync = new();
    private int _nextVoiceCursor;
    private int _nextChimeCursor;
    private int _noiseSeed = 2026;
    private long _lastObservedSamplePosition;

    public ChordPreviewSynthesizer()
    {
        for (int i = 0; i < _voices.Length; i++)
        {
            _voices[i] = new StringVoice();
        }
    }

    public double StrumStaggerMs { get; set; } = 20.0;
    public double NoteDurationSeconds { get; set; } = 1.6;
    public float MasterGain { get; set; } = 0.8f;

    public bool IsActive
    {
        get
        {
            lock (_sync)
            {
                for (int i = 0; i < _voices.Length; i++)
                {
                    if (_voices[i].Active)
                    {
                        return true;
                    }
                }

                for (int i = 0; i < _chimeVoices.Length; i++)
                {
                    if (_chimeVoices[i].Active)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }

    /// <summary>
    /// Schedules a chord preview by preset name on the live <see cref="IAudioOutputSource"/> stream.
    /// </summary>
    public void TriggerChord(string chordName, int sampleRate = 48000, long startSamplePosition = -1, int capoFret = 0)
    {
        ReadOnlySpan<int> frets = GuitarChordPresets.GetFrets(chordName);
        TriggerChord(frets, sampleRate, startSamplePosition, capoFret);
    }

    /// <summary>
    /// Schedules a 6-string chord preview on the live <see cref="IAudioOutputSource"/> stream.
    /// </summary>
    public void TriggerChord(ReadOnlySpan<int> fretsLowEToHighE, int sampleRate = 48000, long startSamplePosition = -1, int capoFret = 0)
    {
        if (fretsLowEToHighE.Length != 6)
        {
            throw new ArgumentException("Chord voicing must specify 6 strings.", nameof(fretsLowEToHighE));
        }

        Span<double> freqs = stackalloc double[6];
        int count = 0;
        for (int s = 0; s < 6; s++)
        {
            if (fretsLowEToHighE[s] >= 0)
            {
                freqs[count++] = GuitarNoteFrequencies.FretToFrequency(s, fretsLowEToHighE[s], capoFret);
            }
        }

        TriggerFrequencies(freqs[..count], sampleRate, startSamplePosition);
    }

    public void TriggerNote(double frequencyHz, int sampleRate = 48000, long startSamplePosition = -1, double? durationSeconds = null)
    {
        Span<double> single = [frequencyHz];
        TriggerFrequencies(single, sampleRate, startSamplePosition, durationSeconds);
    }

    public void TriggerFrequencies(
        ReadOnlySpan<double> frequenciesHz,
        int sampleRate = 48000,
        long startSamplePosition = -1,
        double? durationSeconds = null)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (frequenciesHz.IsEmpty)
        {
            return;
        }

        double durSec = Math.Max(0.1, durationSeconds ?? NoteDurationSeconds);
        float perVoiceGain = MasterGain / MathF.Sqrt(frequenciesHz.Length);
        double staggerSamples = Math.Max(0.0, StrumStaggerMs) * sampleRate / 1000.0;

        lock (_sync)
        {
            long baseSample = startSamplePosition >= 0 ? startSamplePosition : _lastObservedSamplePosition;
            PrepareVoicesLocked(frequenciesHz.Length, sampleRate);

            for (int i = 0; i < frequenciesHz.Length; i++)
            {
                double f = frequenciesHz[i];
                if (f <= 40.0 || f > 3000.0)
                {
                    continue;
                }

                long voiceStart = baseSample + (long)Math.Round(i * staggerSamples);
                long voiceEnd = voiceStart + (long)Math.Round(durSec * sampleRate);
                InitializeVoiceLocked(f, sampleRate, voiceStart, voiceEnd, perVoiceGain);
            }
        }
    }

    /// <summary>
    /// Schedules a sequence of single notes (e.g., technical exercise / arpeggio preview).
    /// </summary>
    public void TriggerSequence(
        ReadOnlySpan<double> frequenciesHz,
        double stepIntervalSeconds,
        int sampleRate = 48000,
        long startSamplePosition = -1,
        double noteDurationSeconds = 0.65)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        lock (_sync)
        {
            long baseSample = startSamplePosition >= 0 ? startSamplePosition : _lastObservedSamplePosition;
            PrepareVoicesLocked(frequenciesHz.Length, sampleRate);

            long stepSamples = Math.Max(1, (long)Math.Round(stepIntervalSeconds * sampleRate));
            long durSamples = Math.Max(1, (long)Math.Round(noteDurationSeconds * sampleRate));

            for (int i = 0; i < frequenciesHz.Length; i++)
            {
                double f = frequenciesHz[i];
                if (f <= 40.0 || f > 3000.0)
                {
                    continue;
                }

                long start = baseSample + i * stepSamples;
                InitializeVoiceLocked(f, sampleRate, start, start + durSamples, MasterGain * 0.75f);
            }
        }
    }

    /// <summary>
    /// Schedules a warm, soft marimba/bell confirmation chime when a tuner string reaches pitch
    /// (2-note ascending fifth for a single string, or a gentle 4-note major arpeggio when all strings are tuned).
    /// </summary>
    public void TriggerConfirmationChime(
        bool completeChord = false,
        int sampleRate = 48000,
        long startSamplePosition = -1)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        lock (_sync)
        {
            ClearChimeVoicesLocked();
            long baseSample = startSamplePosition >= 0 ? startSamplePosition : _lastObservedSamplePosition;

            if (!completeChord)
            {
                // Clean GuitarTuna-like melodic "ba-ding" fifth (D5 -> A5 with 47 ms legato overlap)
                long step = (long)Math.Round(0.068 * sampleRate);
                ScheduleChimeVoiceLocked(587.33, sampleRate, baseSample, 0.115, MasterGain * 0.22f);
                ScheduleChimeVoiceLocked(880.00, sampleRate, baseSample + step, 0.42, MasterGain * 0.26f);
            }
            else
            {
                // Clean ascending major arpeggio (D5 -> F#5 -> A5 -> D6) when all 6 strings are tuned
                long step = (long)Math.Round(0.058 * sampleRate);
                ScheduleChimeVoiceLocked(587.33, sampleRate, baseSample, 0.105, MasterGain * 0.20f);
                ScheduleChimeVoiceLocked(739.99, sampleRate, baseSample + step, 0.105, MasterGain * 0.21f);
                ScheduleChimeVoiceLocked(880.00, sampleRate, baseSample + 2 * step, 0.115, MasterGain * 0.22f);
                ScheduleChimeVoiceLocked(1174.66, sampleRate, baseSample + 3 * step, 0.46, MasterGain * 0.24f);
            }
        }
    }

    /// <summary>
    /// Renders the tuner confirmation chime synchronously to a PCM float array.
    /// </summary>
    public float[] RenderConfirmationChimePcm(
        bool completeChord = false,
        int sampleRate = 48000,
        double durationSeconds = 0.8)
    {
        int sampleCount = Math.Max(1, (int)Math.Round(durationSeconds * sampleRate));
        float[] output = new float[sampleCount];

        var tempSynth = new ChordPreviewSynthesizer
        {
            MasterGain = MasterGain
        };
        tempSynth.TriggerConfirmationChime(completeChord, sampleRate, startSamplePosition: 0);
        tempSynth.RenderSamples(output, samplePosition: 0, sampleRate);
        return output;
    }

    public void Stop()
    {
        lock (_sync)
        {
            ClearAllVoicesLocked();
        }
    }

    /// <summary>
    /// Renders a chord synchronously to a PCM float array using Karplus-Strong synthesis.
    /// </summary>
    public float[] RenderChordPcm(string chordName, int sampleRate = 48000, double durationSeconds = 1.6, int capoFret = 0)
    {
        int sampleCount = Math.Max(1, (int)Math.Round(durationSeconds * sampleRate));
        float[] output = new float[sampleCount];

        // Use a dedicated instance so offline rendering does not interrupt live stream playback.
        var tempSynth = new ChordPreviewSynthesizer
        {
            StrumStaggerMs = StrumStaggerMs,
            NoteDurationSeconds = durationSeconds,
            MasterGain = MasterGain
        };
        tempSynth.TriggerChord(chordName, sampleRate, startSamplePosition: 0, capoFret);
        tempSynth.RenderSamples(output, samplePosition: 0, sampleRate);
        return output;
    }

    /// <summary>
    /// Renders a single note synchronously to a PCM float array using Karplus-Strong synthesis.
    /// </summary>
    public float[] RenderNotePcm(double frequencyHz, int sampleRate = 48000, double durationSeconds = 1.2)
    {
        int sampleCount = Math.Max(1, (int)Math.Round(durationSeconds * sampleRate));
        float[] output = new float[sampleCount];

        var tempSynth = new ChordPreviewSynthesizer
        {
            StrumStaggerMs = 0.0,
            NoteDurationSeconds = durationSeconds,
            MasterGain = MasterGain
        };
        tempSynth.TriggerNote(frequencyHz, sampleRate, startSamplePosition: 0, durationSeconds);
        tempSynth.RenderSamples(output, samplePosition: 0, sampleRate);
        return output;
    }

    public int RenderSamples(Span<float> destination, long samplePosition, int sampleRate)
    {
        destination.Clear();
        if (destination.IsEmpty)
        {
            return 0;
        }

        long bufferStart = samplePosition;
        long bufferEnd = samplePosition + destination.Length;
        int maxActiveWritten = 0;

        lock (_sync)
        {
            _lastObservedSamplePosition = bufferEnd;

            for (int v = 0; v < _voices.Length; v++)
            {
                StringVoice voice = _voices[v];
                if (!voice.Active)
                {
                    continue;
                }

                if (bufferEnd <= voice.StartSample)
                {
                    maxActiveWritten = destination.Length;
                    continue;
                }

                if (bufferStart >= voice.EndSample)
                {
                    voice.Active = false;
                    continue;
                }

                int localStart = (int)Math.Max(0, voice.StartSample - bufferStart);
                int localEnd = (int)Math.Min(destination.Length, voice.EndSample - bufferStart);
                int attackSamples = Math.Max(1, (int)(sampleRate * ATTACK_SECONDS));
                long fadeSamples = Math.Min(voice.EndSample - voice.StartSample, (long)(sampleRate * RELEASE_SECONDS));
                long fadeStartSample = voice.EndSample - fadeSamples;

                for (int i = localStart; i < localEnd; i++)
                {
                    long globalSample = bufferStart + i;
                    int idx = voice.WriteIndex;
                    float current = voice.DelayLine[idx];

                    // Averaging low-pass loop filter with frequency-appropriate damping
                    float avg = voice.Damping * 0.5f * (current + voice.PrevSample);
                    voice.PrevSample = current;

                    // First-order all-pass fractional delay filter for exact tuning
                    float allPassOut = voice.AllPassCoeff * (avg - voice.AllPassPrevOut) + voice.AllPassPrevIn;
                    voice.AllPassPrevIn = avg;
                    voice.AllPassPrevOut = allPassOut;

                    voice.DelayLine[idx] = allPassOut;
                    voice.WriteIndex = (idx + 1) % voice.DelayLength;

                    float env = 1f;
                    if (voice.RenderedSamples < attackSamples)
                    {
                        float t = (float)voice.RenderedSamples / attackSamples;
                        env = t * t * (3f - 2f * t);
                    }

                    voice.RenderedSamples++;

                    if (globalSample >= fadeStartSample && fadeSamples > 0)
                    {
                        env *= (float)(voice.EndSample - globalSample) / fadeSamples;
                    }

                    destination[i] += current * voice.Gain * env;
                    if (i + 1 > maxActiveWritten)
                    {
                        maxActiveWritten = i + 1;
                    }
                }

                if (bufferEnd >= voice.EndSample)
                {
                    voice.Active = false;
                }
            }

            for (int c = 0; c < _chimeVoices.Length; c++)
            {
                ref ChimeVoice chime = ref _chimeVoices[c];
                if (!chime.Active)
                {
                    continue;
                }

                if (bufferEnd <= chime.StartSample)
                {
                    maxActiveWritten = destination.Length;
                    continue;
                }

                if (bufferStart >= chime.EndSample)
                {
                    chime.Active = false;
                    continue;
                }

                int localStart = (int)Math.Max(0, chime.StartSample - bufferStart);
                int localEnd = (int)Math.Min(destination.Length, chime.EndSample - bufferStart);
                long releaseStartSample = chime.EndSample - chime.ReleaseSamples;

                for (int i = localStart; i < localEnd; i++)
                {
                    long globalSample = bufferStart + i;
                    double re = chime.PhasorRe;
                    double im = chime.PhasorIm;

                    // Fundamental + warm 2nd harmonic + fast-decaying soft bell 3rd partial via Chebyshev identities
                    float s1 = (float)im;
                    float s2 = (float)(2.0 * re * im);
                    float s3 = (float)(im * (3.0 - 4.0 * im * im));
                    float raw = s1 * chime.Env1 + s2 * chime.Env2 + s3 * chime.Env3;

                    chime.PhasorRe = re * chime.StepCos - im * chime.StepSin;
                    chime.PhasorIm = re * chime.StepSin + im * chime.StepCos;
                    chime.Env1 *= chime.Decay1;
                    chime.Env2 *= chime.Decay2;
                    chime.Env3 *= chime.Decay3;

                    float env = 1f;
                    if (chime.RenderedSamples < chime.AttackSamples)
                    {
                        float t = (float)chime.RenderedSamples / chime.AttackSamples;
                        env = t * t * (3f - 2f * t);
                    }

                    chime.RenderedSamples++;

                    if (globalSample >= releaseStartSample && chime.ReleaseSamples > 0)
                    {
                        float tr = Math.Clamp((float)(chime.EndSample - globalSample) / chime.ReleaseSamples, 0f, 1f);
                        env *= tr * tr * (3f - 2f * tr);
                    }

                    destination[i] += raw * chime.Gain * env;
                    if (i + 1 > maxActiveWritten)
                    {
                        maxActiveWritten = i + 1;
                    }
                }

                if (bufferEnd >= chime.EndSample)
                {
                    chime.Active = false;
                }
            }
        }

        for (int i = 0; i < maxActiveWritten; i++)
        {
            destination[i] = Math.Clamp(destination[i], -1f, 1f);
        }

        return maxActiveWritten;
    }

    private void InitializeVoiceLocked(double frequencyHz, int sampleRate, long startSample, long endSample, float gain)
    {
        StringVoice voice = _voices[_nextVoiceCursor];
        _nextVoiceCursor = (_nextVoiceCursor + 1) % _voices.Length;

        double exactPeriod = sampleRate / frequencyHz;
        int delayLen = (int)Math.Floor(exactPeriod - 0.6);
        delayLen = Math.Clamp(delayLen, 8, MaxDelayLineLength - 1);

        double fractional = (exactPeriod - 0.5) - delayLen;
        fractional = Math.Clamp(fractional, 0.05, 1.15);
        float allPassCoeff = (float)((1.0 - fractional) / (1.0 + fractional));

        // Balanced per-period decay across bass and treble strings (~50% retention per second).
        double decayPerPeriod = Math.Pow(0.50, 1.0 / frequencyHz);

        voice.Active = true;
        voice.StartSample = startSample;
        voice.EndSample = endSample;
        voice.DelayLength = delayLen;
        voice.WriteIndex = 0;
        voice.RenderedSamples = 0;
        voice.AllPassCoeff = allPassCoeff;
        voice.AllPassPrevIn = 0f;
        voice.AllPassPrevOut = 0f;
        voice.PrevSample = 0f;
        voice.Damping = (float)Math.Clamp(decayPerPeriod, 0.985, 0.9995);
        voice.Gain = gain;

        // Low-pass filtered noise burst + subtle fundamental pluck body so every string has reliable pitch energy
        float prevNoise = 0f;
        for (int i = 0; i < delayLen; i++)
        {
            _noiseSeed = unchecked(_noiseSeed * 1664525 + 1013904223);
            float white = ((_noiseSeed >> 8) & 0xFFFF) / 32768f - 1f;
            float lp = 0.55f * white + 0.45f * prevNoise;
            prevNoise = lp;
            float body = 0.36f * MathF.Sin(2f * MathF.PI * i / delayLen);
            voice.DelayLine[i] = lp + body;
        }

        // Zero-phase circular [0.25, 0.5, 0.25] smoothing pass for a warm finger-plucked tone without harsh snap
        float firstOrig = voice.DelayLine[0];
        float prevOrig = voice.DelayLine[delayLen - 1];
        double sumSq = 0.0;
        for (int i = 0; i < delayLen; i++)
        {
            float currOrig = voice.DelayLine[i];
            float nextOrig = (i + 1 < delayLen) ? voice.DelayLine[i + 1] : firstOrig;
            float smoothed = 0.25f * prevOrig + 0.50f * currOrig + 0.25f * nextOrig;
            prevOrig = currOrig;
            voice.DelayLine[i] = smoothed;
            sumSq += smoothed * smoothed;
        }

        // Normalize excitation RMS and remove DC component
        float mean = 0f;
        for (int i = 0; i < delayLen; i++)
        {
            mean += voice.DelayLine[i];
        }

        mean /= delayLen;
        float rmsScale = sumSq > 1e-8 ? 0.45f / MathF.Sqrt((float)(sumSq / delayLen)) : 1f;
        for (int i = 0; i < delayLen; i++)
        {
            voice.DelayLine[i] = (voice.DelayLine[i] - mean) * rmsScale;
        }
    }

    private void PrepareVoicesLocked(int count, int sampleRate)
    {
        long end = _lastObservedSamplePosition + (long)(sampleRate * RELEASE_SECONDS);
        int releasing = 0;
        for (int i = 0; i < _voices.Length; i++)
        {
            StringVoice voice = _voices[i];
            if (voice.Active && voice.StartSample < _lastObservedSamplePosition)
            {
                voice.EndSample = Math.Min(voice.EndSample, end);
                (_voices[releasing], _voices[i]) = (voice, _voices[releasing]);
                releasing++;
            }
            else
            {
                voice.Active = false;
            }
        }

        int capacity = _voices.Length;
        if (count + releasing > capacity)
        {
            Array.Resize(ref _voices, count + releasing);
            for (int i = capacity; i < _voices.Length; i++)
            {
                _voices[i] = new StringVoice();
            }
        }

        _nextVoiceCursor = releasing;
    }

    private void ScheduleChimeVoiceLocked(
        double frequencyHz,
        int sampleRate,
        long startSample,
        double durationSeconds,
        float gain)
    {
        if (frequencyHz <= 40.0 || frequencyHz >= sampleRate * 0.45)
        {
            return;
        }

        ref ChimeVoice chime = ref _chimeVoices[_nextChimeCursor];
        _nextChimeCursor = (_nextChimeCursor + 1) % _chimeVoices.Length;

        long durSamples = Math.Max(64, (long)Math.Round(durationSeconds * sampleRate));
        double omega = 2.0 * Math.PI * frequencyHz / sampleRate;

        chime.Active = true;
        chime.StartSample = startSample;
        chime.EndSample = startSample + durSamples;
        chime.AttackSamples = Math.Max(8, (int)Math.Round(0.008 * sampleRate));
        chime.ReleaseSamples = (int)Math.Min(durSamples / 2, Math.Max(16, (long)Math.Round(0.032 * sampleRate)));
        chime.RenderedSamples = 0;
        chime.PhasorRe = 1.0;
        chime.PhasorIm = 0.0;
        chime.StepCos = Math.Cos(omega);
        chime.StepSin = Math.Sin(omega);
        chime.Env1 = 1.0f;
        chime.Env2 = 0.22f;
        chime.Env3 = 0.055f;
        chime.Decay1 = MathF.Exp(-1f / (sampleRate * 0.19f));
        chime.Decay2 = MathF.Exp(-1f / (sampleRate * 0.10f));
        chime.Decay3 = MathF.Exp(-1f / (sampleRate * 0.045f));
        chime.Gain = gain;
    }

    private void ClearChimeVoicesLocked()
    {
        for (int i = 0; i < _chimeVoices.Length; i++)
        {
            _chimeVoices[i].Active = false;
        }

        _nextChimeCursor = 0;
    }

    private void ClearAllVoicesLocked()
    {
        for (int i = 0; i < _voices.Length; i++)
        {
            _voices[i].Active = false;
        }

        ClearChimeVoicesLocked();
    }
}
