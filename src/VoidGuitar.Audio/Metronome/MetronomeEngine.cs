using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio;

/// <summary>
/// Strictly sample-counter-driven metronome engine implementing <see cref="IAudioOutputSource"/>.
/// Guarantees zero wall-clock timer jitter, supports 20–260 BPM, 2/4..7/8 signatures,
/// subdivisions, 1–2 bar count-in, 4 click timbres, SpeedTrainer, MutedBars, and BeatTimestamp events.
/// Zero heap allocations in <see cref="RenderSamples"/>.
/// </summary>
public sealed class MetronomeEngine : IAudioOutputSource
{
    public const double MinBpm = 20.0;
    public const double MaxBpm = 260.0;
    private const int MaxVoices = 12;

    private struct ActiveClickVoice
    {
        public bool Active;
        public long StartSample;
        public MetronomeClickSound Sound;
        public int Variant; // 0 = Accent, 1 = Beat, 2 = Subdivision
        public float Gain;
    }

    private readonly ActiveClickVoice[] _voices = new ActiveClickVoice[MaxVoices];
    private readonly Lock _sync = new();

    // Precomputed click wavetables indexed by [sound][variant] (3 variants: Accent, Regular, Subdivision)
    private readonly float[][] _wavetables = new float[4 * 3][];
    private int _wavetableSampleRate;

    private MetronomeOptions _options = new();
    private double _currentBpm = 100.0;
    private long _segmentStartSample = -1;
    private long _segmentStepIndex;
    private int _stepInBar;
    private int _completedBars;
    private int _barsInSpeedStep;
    private bool _isPlaying;
    private bool _needsAnchor;

    public MetronomeEngine(MetronomeOptions? options = null, MetronomeBlankingWindow? blankingWindow = null)
    {
        BlankingWindow = blankingWindow;
        Configure(options ?? new MetronomeOptions());
    }

    public MetronomeBlankingWindow? BlankingWindow { get; set; }

    public event Action<MetronomeBeatEvent>? BeatTriggered;

    public bool IsPlaying
    {
        get
        {
            lock (_sync)
            {
                return _isPlaying;
            }
        }
    }

    public double CurrentBpm
    {
        get
        {
            lock (_sync)
            {
                return _currentBpm;
            }
        }
    }

    public MetronomeOptions Options
    {
        get
        {
            lock (_sync)
            {
                return _options;
            }
        }
    }

    public void Configure(MetronomeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        double clampedBpm = Math.Clamp(options.Bpm, MinBpm, MaxBpm);
        int clampedCountIn = Math.Clamp(options.CountInBars, 0, 4);
        float clampedVol = Math.Clamp(options.Volume, 0f, 1f);

        SpeedTrainerOptions speed = options.SpeedTrainer;
        if (speed.Enabled)
        {
            speed = speed with
            {
                StartBpm = Math.Clamp(speed.StartBpm, MinBpm, MaxBpm),
                TargetBpm = Math.Clamp(speed.TargetBpm, MinBpm, MaxBpm),
                BpmStep = Math.Max(0.5, Math.Abs(speed.BpmStep)),
                BarsPerStep = Math.Max(1, speed.BarsPerStep)
            };
        }

        MutedBarsOptions muted = options.MutedBars;
        if (muted.Enabled)
        {
            muted = muted with
            {
                PlayBars = Math.Max(1, muted.PlayBars),
                MuteBars = Math.Max(1, muted.MuteBars)
            };
        }

        lock (_sync)
        {
            bool bpmChanged = Math.Abs(clampedBpm - _options.Bpm) > 1e-6
                || speed.Enabled != _options.SpeedTrainer.Enabled
                || Math.Abs(speed.StartBpm - _options.SpeedTrainer.StartBpm) > 1e-6;

            bool rhythmChanged = options.Subdivision != _options.Subdivision ||
                options.TimeSignature != _options.TimeSignature;
            if (!_isPlaying || bpmChanged || rhythmChanged)
            {
                double bpm = speed.Enabled ? speed.StartBpm : clampedBpm;
                if (_isPlaying && _segmentStartSample >= 0)
                {
                    // Anchor the pending pulse using the previous grid before applying new settings.
                    ReanchorAtCurrentStepLocked(bpmChanged ? bpm : _currentBpm);
                    if (rhythmChanged)
                    {
                        int oldSubdivision = (int)_options.Subdivision;
                        int newSubdivision = (int)options.Subdivision;
                        int stepsPerBar = newSubdivision * options.TimeSignature.BeatsPerBar;
                        _stepInBar = (int)Math.Ceiling((double)_stepInBar * newSubdivision / oldSubdivision) % stepsPerBar;
                    }
                }
                else
                {
                    _currentBpm = bpm;
                }
            }

            _options = options with
            {
                Bpm = clampedBpm,
                CountInBars = clampedCountIn,
                Volume = clampedVol,
                SpeedTrainer = speed,
                MutedBars = muted
            };
        }
    }

    public void SetBpm(double bpm)
    {
        double clamped = Math.Clamp(bpm, MinBpm, MaxBpm);
        lock (_sync)
        {
            if (_isPlaying && _segmentStartSample >= 0 && Math.Abs(clamped - _currentBpm) > 1e-6)
            {
                ReanchorAtCurrentStepLocked(clamped);
            }
            else
            {
                _currentBpm = clamped;
            }

            _options = _options with { Bpm = clamped };
        }
    }

    public void Start(long anchorSamplePosition = -1)
    {
        lock (_sync)
        {
            _isPlaying = true;
            _currentBpm = _options.SpeedTrainer.Enabled
                ? _options.SpeedTrainer.StartBpm
                : _options.Bpm;
            _segmentStartSample = anchorSamplePosition;
            _needsAnchor = anchorSamplePosition < 0;
            _segmentStepIndex = 0;
            _stepInBar = 0;
            _completedBars = 0;
            _barsInSpeedStep = 0;
            ClearVoicesLocked();
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            _isPlaying = false;
            _segmentStartSample = -1;
            _needsAnchor = false;
            ClearVoicesLocked();
        }
    }

    /// <summary>
    /// Pulls sample-accurate metronome clicks into <paramref name="destination"/> with zero heap allocations.
    /// </summary>
    public int RenderSamples(Span<float> destination, long samplePosition, int sampleRate)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        destination.Clear();

        Span<MetronomeBeatEvent> emittedEvents = stackalloc MetronomeBeatEvent[16];
        int emittedCount = 0;
        bool anyAudioWritten = false;

        lock (_sync)
        {
            if (!_isPlaying)
            {
                return 0;
            }

            EnsureWavetablesLocked(sampleRate);

            if (_needsAnchor || _segmentStartSample < 0)
            {
                _segmentStartSample = samplePosition;
                _segmentStepIndex = 0;
                _needsAnchor = false;
            }

            long bufferStart = samplePosition;
            long bufferEnd = samplePosition + destination.Length;
            int subdivisionsPerBeat = (int)_options.Subdivision;
            int beatsPerBar = _options.TimeSignature.BeatsPerBar;
            int stepsPerBar = beatsPerBar * subdivisionsPerBeat;

            double samplesPerStep = (60.0 * sampleRate) / (_currentBpm * subdivisionsPerBeat);
            long nextStepSample = _segmentStartSample + (long)Math.Round(_segmentStepIndex * samplesPerStep);

            // Fast-forward if caller jumped ahead of _segmentStartSample
            if (nextStepSample < bufferStart)
            {
                long stepsBehind = (long)Math.Floor((bufferStart - _segmentStartSample) / samplesPerStep);
                if (stepsBehind > _segmentStepIndex)
                {
                    long deltaSteps = stepsBehind - _segmentStepIndex;
                    _segmentStepIndex = stepsBehind;
                    long totalStepsInCycle = _stepInBar + deltaSteps;
                    _completedBars += (int)(totalStepsInCycle / stepsPerBar);
                    _stepInBar = (int)(totalStepsInCycle % stepsPerBar);
                    nextStepSample = _segmentStartSample + (long)Math.Round(_segmentStepIndex * samplesPerStep);
                    while (nextStepSample < bufferStart)
                    {
                        _segmentStepIndex++;
                        _stepInBar++;
                        if (_stepInBar >= stepsPerBar)
                        {
                            _stepInBar = 0;
                            _completedBars++;
                        }

                        nextStepSample = _segmentStartSample + (long)Math.Round(_segmentStepIndex * samplesPerStep);
                    }
                }
            }

            while (nextStepSample < bufferEnd)
            {
                if (nextStepSample >= bufferStart)
                {
                    int beatIndexZeroBased = _stepInBar / subdivisionsPerBeat;
                    int subIndex = _stepInBar % subdivisionsPerBeat;
                    bool isCountIn = _completedBars < _options.CountInBars;
                    int displayBarNumber = isCountIn
                        ? _completedBars - _options.CountInBars // -2, -1 for count-in
                        : (_completedBars - _options.CountInBars) + 1;

                    bool isMuted = false;
                    if (!isCountIn && _options.MutedBars.Enabled)
                    {
                        int cycle = _options.MutedBars.PlayBars + _options.MutedBars.MuteBars;
                        int barInCycle = (_completedBars - _options.CountInBars) % cycle;
                        isMuted = barInCycle >= _options.MutedBars.PlayBars;
                    }

                    bool isAccent = _options.AccentFirstBeat && beatIndexZeroBased == 0 && subIndex == 0;

                    if (!isMuted)
                    {
                        int variant = subIndex > 0 ? 2 : (isAccent ? 0 : 1);
                        float subGain = subIndex > 0 ? 0.48f : (isAccent ? 1.0f : 0.78f);
                        SpawnVoiceLocked(nextStepSample, _options.ClickSound, variant, _options.Volume * subGain);
                        BlankingWindow?.RecordOutputBeat(nextStepSample, bufferStart, sampleRate);
                    }

                    if (emittedCount < emittedEvents.Length)
                    {
                        emittedEvents[emittedCount++] = new MetronomeBeatEvent(
                            SamplePosition: nextStepSample,
                            SampleRate: sampleRate,
                            BarNumber: displayBarNumber,
                            BeatInBar: beatIndexZeroBased + 1,
                            SubdivisionIndex: subIndex,
                            IsAccent: isAccent,
                            IsCountIn: isCountIn,
                            IsMuted: isMuted,
                            CurrentBpm: _currentBpm);
                    }
                }

                _segmentStepIndex++;
                _stepInBar++;

                if (_stepInBar >= stepsPerBar)
                {
                    _stepInBar = 0;
                    _completedBars++;

                    if (_options.SpeedTrainer.Enabled && _completedBars > _options.CountInBars)
                    {
                        _barsInSpeedStep++;
                        if (_barsInSpeedStep >= _options.SpeedTrainer.BarsPerStep)
                        {
                            _barsInSpeedStep = 0;
                            double nextBpm = ComputeNextSpeedTrainerBpm(_currentBpm, _options.SpeedTrainer);
                            if (Math.Abs(nextBpm - _currentBpm) > 1e-6)
                            {
                                // Anchor exactly on the bar boundary sample so BPM step has zero phase drift.
                                _segmentStartSample += (long)Math.Round(_segmentStepIndex * samplesPerStep);
                                _segmentStepIndex = 0;
                                _currentBpm = nextBpm;
                                samplesPerStep = (60.0 * sampleRate) / (_currentBpm * subdivisionsPerBeat);
                            }
                        }
                    }
                }

                nextStepSample = _segmentStartSample + (long)Math.Round(_segmentStepIndex * samplesPerStep);
            }

            // Mix active click voices
            for (int v = 0; v < MaxVoices; v++)
            {
                ref ActiveClickVoice voice = ref _voices[v];
                if (!voice.Active)
                {
                    continue;
                }

                float[] wavetable = _wavetables[((int)voice.Sound * 3) + voice.Variant];
                long voiceEnd = voice.StartSample + wavetable.Length;

                long overlapStart = Math.Max(bufferStart, voice.StartSample);
                long overlapEnd = Math.Min(bufferEnd, voiceEnd);

                if (overlapStart < overlapEnd)
                {
                    anyAudioWritten = true;
                    int dstOffset = (int)(overlapStart - bufferStart);
                    int srcOffset = (int)(overlapStart - voice.StartSample);
                    int count = (int)(overlapEnd - overlapStart);
                    float gain = voice.Gain;

                    for (int i = 0; i < count; i++)
                    {
                        destination[dstOffset + i] += wavetable[srcOffset + i] * gain;
                    }
                }

                if (voiceEnd <= bufferEnd)
                {
                    voice.Active = false;
                }
            }

            if (anyAudioWritten)
            {
                for (int i = 0; i < destination.Length; i++)
                {
                    destination[i] = Math.Clamp(destination[i], -1f, 1f);
                }
            }
        }

        // Invoke event subscribers outside lock to avoid re-entrancy deadlocks.
        Action<MetronomeBeatEvent>? handler = BeatTriggered;
        if (handler is not null)
        {
            for (int i = 0; i < emittedCount; i++)
            {
                handler(emittedEvents[i]);
            }
        }

        return destination.Length;
    }

    private void ReanchorAtCurrentStepLocked(double newBpm)
    {
        if (_wavetableSampleRate > 0)
        {
            int sub = (int)_options.Subdivision;
            double oldStepSamples = (60.0 * _wavetableSampleRate) / (_currentBpm * sub);
            _segmentStartSample += (long)Math.Round(_segmentStepIndex * oldStepSamples);
            _segmentStepIndex = 0;
        }

        _currentBpm = newBpm;
    }

    private static double ComputeNextSpeedTrainerBpm(double current, SpeedTrainerOptions speed)
    {
        double target = speed.TargetBpm;
        double step = speed.BpmStep;
        if (Math.Abs(target - current) <= 1e-6)
        {
            return current;
        }

        double next = target > current
            ? Math.Min(target, current + step)
            : Math.Max(target, current - step);

        return Math.Clamp(next, MinBpm, MaxBpm);
    }

    private void SpawnVoiceLocked(long startSample, MetronomeClickSound sound, int variant, float gain)
    {
        int slot = -1;
        long oldestSample = long.MaxValue;
        int oldestSlot = 0;

        for (int i = 0; i < MaxVoices; i++)
        {
            if (!_voices[i].Active)
            {
                slot = i;
                break;
            }

            if (_voices[i].StartSample < oldestSample)
            {
                oldestSample = _voices[i].StartSample;
                oldestSlot = i;
            }
        }

        if (slot < 0)
        {
            slot = oldestSlot;
        }

        _voices[slot] = new ActiveClickVoice
        {
            Active = true,
            StartSample = startSample,
            Sound = sound,
            Variant = variant,
            Gain = gain
        };
    }

    private void ClearVoicesLocked()
    {
        for (int i = 0; i < MaxVoices; i++)
        {
            _voices[i].Active = false;
        }
    }

    private void EnsureWavetablesLocked(int sampleRate)
    {
        if (_wavetableSampleRate == sampleRate && _wavetables[0] is not null)
        {
            return;
        }

        _wavetableSampleRate = sampleRate;
        for (int s = 0; s < 4; s++)
        {
            var sound = (MetronomeClickSound)s;
            for (int v = 0; v < 3; v++)
            {
                _wavetables[s * 3 + v] = SynthesizeClickWavetable(sound, v, sampleRate);
            }
        }
    }

    private static float[] SynthesizeClickWavetable(MetronomeClickSound sound, int variant, int sampleRate)
    {
        // variant: 0 = Accent, 1 = Regular Beat, 2 = Subdivision
        double pitchMult = variant == 0 ? 1.32 : (variant == 2 ? 0.82 : 1.0);

        return sound switch
        {
            MetronomeClickSound.Woodblock => SynthesizeWoodblock(sampleRate, 880.0 * pitchMult),
            MetronomeClickSound.DigitalClick => SynthesizeDigitalClick(sampleRate, 1750.0 * pitchMult),
            MetronomeClickSound.Cowbell => SynthesizeCowbell(sampleRate, 540.0 * pitchMult),
            MetronomeClickSound.SoftBeep => SynthesizeSoftBeep(sampleRate, 660.0 * pitchMult),
            _ => SynthesizeWoodblock(sampleRate, 880.0 * pitchMult)
        };
    }

    private static float[] SynthesizeWoodblock(int sampleRate, double baseFreq)
    {
        int len = Math.Max(16, (int)(sampleRate * 0.022));
        float[] buf = new float[len];
        for (int i = 0; i < len; i++)
        {
            double t = (double)i / sampleRate;
            double attack = Math.Min(1.0, t / 0.0004);
            double env = attack * Math.Exp(-t / 0.0045);
            double wave = 0.72 * Math.Sin(2.0 * Math.PI * baseFreq * t)
                        + 0.28 * Math.Sin(2.0 * Math.PI * (baseFreq * 1.52) * t);
            buf[i] = (float)(wave * env);
        }

        return buf;
    }

    private static float[] SynthesizeDigitalClick(int sampleRate, double baseFreq)
    {
        int len = Math.Max(8, (int)(sampleRate * 0.005));
        float[] buf = new float[len];
        for (int i = 0; i < len; i++)
        {
            double t = (double)i / sampleRate;
            double env = Math.Exp(-t / 0.0012);
            double wave = Math.Sin(2.0 * Math.PI * baseFreq * t);
            buf[i] = (float)(wave * env);
        }

        return buf;
    }

    private static float[] SynthesizeCowbell(int sampleRate, double baseFreq)
    {
        int len = Math.Max(16, (int)(sampleRate * 0.036));
        float[] buf = new float[len];
        double f1 = baseFreq;
        double f2 = baseFreq * 1.4815;
        for (int i = 0; i < len; i++)
        {
            double t = (double)i / sampleRate;
            double attack = Math.Min(1.0, t / 0.0005);
            double env = attack * Math.Exp(-t / 0.009);
            double s1 = Math.Sign(Math.Sin(2.0 * Math.PI * f1 * t)) * 0.4 + Math.Sin(2.0 * Math.PI * f1 * t) * 0.6;
            double s2 = Math.Sign(Math.Sin(2.0 * Math.PI * f2 * t)) * 0.4 + Math.Sin(2.0 * Math.PI * f2 * t) * 0.6;
            buf[i] = (float)((0.55 * s1 + 0.45 * s2) * env * 0.85);
        }

        return buf;
    }

    private static float[] SynthesizeSoftBeep(int sampleRate, double baseFreq)
    {
        int len = Math.Max(16, (int)(sampleRate * 0.026));
        float[] buf = new float[len];
        for (int i = 0; i < len; i++)
        {
            double t = (double)i / sampleRate;
            double window = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (len - 1)));
            double wave = Math.Sin(2.0 * Math.PI * baseFreq * t);
            buf[i] = (float)(wave * window * 0.9);
        }

        return buf;
    }
}
