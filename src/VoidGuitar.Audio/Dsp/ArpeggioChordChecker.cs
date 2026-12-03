namespace VoidGuitar.Audio;

public enum ArpeggioStringStatus
{
    Pending = 0,
    Clean = 1,
    WrongNote = 2,
    MutedOrMissing = 3,
    NotExpected = 4
}

public readonly record struct ArpeggioStringCheckResult(
    int StringNumber,
    int? ExpectedMidiNote,
    string ExpectedNoteName,
    ArpeggioStringStatus Status,
    int? DetectedMidiNote,
    string? DetectedNoteName,
    float CentsError,
    float Confidence);

public sealed record ArpeggioCheckState(
    string ChordName,
    IReadOnlyList<ArpeggioStringCheckResult> StringsLowToHigh,
    int CurrentActiveStringNumber,
    bool IsComplete,
    bool IsSuccess,
    int CleanCount,
    int ExpectedSoundingCount);

/// <summary>
/// String-by-string arpeggio verifier for difficult and barre chords (e.g., F, Bm).
/// Tracks slow top-to-bottom string plucks (6th string down to 1st string) using
/// <see cref="SpectralFluxOnsetDetector"/> and <see cref="YinPitchDetector"/>, marking each
/// string as <see cref="ArpeggioStringStatus.Clean"/>, <see cref="ArpeggioStringStatus.WrongNote"/>,
/// or <see cref="ArpeggioStringStatus.MutedOrMissing"/>.
/// </summary>
public sealed class ArpeggioChordChecker
{
    private readonly SpectralFluxOnsetDetector _onsetDetector;
    private readonly YinPitchDetector _pitchDetector;
    private readonly int?[] _expectedMidiLowToHigh = new int?[6];
    private readonly ArpeggioStringCheckResult[] _results = new ArpeggioStringCheckResult[6];
    private readonly List<int> _soundingOrderIndices = new(6);
    private readonly float[] _ringBuffer;
    private readonly float[] _analysisWindow;

    private int _ringWriteIndex;
    private int _samplesFilled;
    private long _totalSamples;

    private int _cursorOrderPos;
    private bool _awaitingPitchAfterOnset;
    private long _onsetSamplePos;
    private int _bestPitchSampleCount;
    private PitchDetectionResult _bestPitchForPendingOnset;

    public ArpeggioChordChecker(
        string chordName,
        ReadOnlySpan<int?> expectedMidiLowToHigh,
        NoiseFloorCalibrator? noiseGate = null,
        MetronomeBlankingWindow? blankingWindow = null,
        int analysisWindowSize = 4096)
    {
        if (expectedMidiLowToHigh.Length != 6)
        {
            throw new ArgumentException("Expected MIDI array must have length 6 (strings 6..1).", nameof(expectedMidiLowToHigh));
        }

        if (analysisWindowSize is < 2048 or > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(analysisWindowSize));
        }

        ChordName = chordName;
        _onsetDetector = new SpectralFluxOnsetDetector(1024, 512, noiseGate, blankingWindow)
        {
            AntiRetriggerMs = 130.0
        };
        _pitchDetector = new YinPitchDetector();
        _ringBuffer = new float[analysisWindowSize];
        _analysisWindow = new float[analysisWindowSize];

        for (int i = 0; i < 6; i++)
        {
            _expectedMidiLowToHigh[i] = expectedMidiLowToHigh[i];
            if (expectedMidiLowToHigh[i] is >= 0)
            {
                _soundingOrderIndices.Add(i);
            }
        }

        Reset();
    }

    public string ChordName { get; }
    public float CentsTolerance { get; set; } = 45.0f;
    public float MinimumPitchConfidence { get; set; } = 0.72f;
    public double SettlingDelayMs { get; set; } = 22.0;
    public double PitchWindowTimeoutMs { get; set; } = 120.0;
    public bool AllowSkippedStringLookahead { get; set; } = true;

    public bool IsComplete => _cursorOrderPos >= _soundingOrderIndices.Count;

    public static ArpeggioChordChecker FromChordFrets(
        string chordName,
        ReadOnlySpan<int> fretsLowEToHighE,
        int capoFret = 0,
        NoiseFloorCalibrator? noiseGate = null,
        MetronomeBlankingWindow? blankingWindow = null)
    {
        if (fretsLowEToHighE.Length != 6)
        {
            throw new ArgumentException("Fret array must have length 6.", nameof(fretsLowEToHighE));
        }

        int?[] midi = new int?[6];
        for (int i = 0; i < 6; i++)
        {
            midi[i] = fretsLowEToHighE[i] >= 0
                ? GuitarNoteFrequencies.StandardTuningMidi[i] + fretsLowEToHighE[i] + capoFret
                : null;
        }

        return new ArpeggioChordChecker(chordName, midi, noiseGate, blankingWindow);
    }

    public static ArpeggioChordChecker FromPreset(
        string chordName,
        int capoFret = 0,
        NoiseFloorCalibrator? noiseGate = null,
        MetronomeBlankingWindow? blankingWindow = null)
    {
        ReadOnlySpan<int> frets = GuitarChordPresets.GetFrets(chordName);
        return FromChordFrets(chordName, frets, capoFret, noiseGate, blankingWindow);
    }

    public void Reset()
    {
        Array.Clear(_ringBuffer);
        _ringWriteIndex = 0;
        _samplesFilled = 0;
        _totalSamples = 0;
        _cursorOrderPos = 0;
        _awaitingPitchAfterOnset = false;
        _onsetSamplePos = 0;
        _bestPitchSampleCount = 0;
        _bestPitchForPendingOnset = PitchDetectionResult.None;
        _onsetDetector.Reset();

        for (int i = 0; i < 6; i++)
        {
            int stringNum = 6 - i;
            int? midi = _expectedMidiLowToHigh[i];
            if (midi is >= 0)
            {
                (_, string expectedName, _, _) = GuitarNoteFrequencies.FrequencyToPitchInfo(
                    GuitarNoteFrequencies.MidiToFrequency(midi.Value));
                _results[i] = new ArpeggioStringCheckResult(
                    stringNum,
                    midi,
                    expectedName,
                    ArpeggioStringStatus.Pending,
                    null,
                    null,
                    0f,
                    0f);
            }
            else
            {
                _results[i] = new ArpeggioStringCheckResult(
                    stringNum,
                    null,
                    "X",
                    ArpeggioStringStatus.NotExpected,
                    null,
                    null,
                    0f,
                    0f);
            }
        }
    }

    public ArpeggioCheckState ProcessFrame(ReadOnlySpan<float> frameSamples, int sampleRate, long frameStartSample = -1)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (frameSamples.IsEmpty || IsComplete)
        {
            return GetState();
        }

        long baseSample = frameStartSample >= 0 ? frameStartSample : _totalSamples;
        for (int i = 0; i < frameSamples.Length; i++)
        {
            _ringBuffer[_ringWriteIndex] = frameSamples[i];
            _ringWriteIndex = (_ringWriteIndex + 1) % _ringBuffer.Length;
            if (_samplesFilled < _ringBuffer.Length)
            {
                _samplesFilled++;
            }
        }

        _totalSamples = baseSample + frameSamples.Length;
        long currentEndSample = _totalSamples;

        OnsetDetectionResult onset = _onsetDetector.ProcessFrame(frameSamples, sampleRate, baseSample);
        if (onset.IsOnset)
        {
            // If previous onset never yielded a confident pitch before the next pluck arrived, mark it MutedOrMissing.
            if (_awaitingPitchAfterOnset && !IsComplete)
            {
                FinalizePendingString(sampleRate);
            }

            if (!IsComplete)
            {
                _awaitingPitchAfterOnset = true;
                _onsetSamplePos = onset.OnsetSamplePosition >= 0 ? onset.OnsetSamplePosition : currentEndSample - frameSamples.Length;
                _bestPitchSampleCount = 0;
                _bestPitchForPendingOnset = PitchDetectionResult.None;
            }
        }

        if (_awaitingPitchAfterOnset && !IsComplete)
        {
            long settlingSamples = (long)Math.Round(SettlingDelayMs * sampleRate / 1000.0);
            long timeoutSamples = (long)Math.Round(PitchWindowTimeoutMs * sampleRate / 1000.0);
            long elapsedSinceOnset = currentEndSample - _onsetSamplePos;

            if (elapsedSinceOnset >= settlingSamples && _samplesFilled >= 2048)
            {
                // Analyze the most recent 2048 samples so the freshly plucked string dominates any decaying earlier string.
                int evalLen = Math.Min(2048, _samplesFilled);
                CopyTailFromRing(evalLen);
                PitchDetectionResult pitch = _pitchDetector.Detect(_analysisWindow.AsSpan(0, evalLen), sampleRate);

                if (pitch.HasPitch && pitch.Confidence >= MinimumPitchConfidence)
                {
                    if (!_bestPitchForPendingOnset.HasPitch || pitch.Confidence > _bestPitchForPendingOnset.Confidence)
                    {
                        _bestPitchForPendingOnset = pitch;
                    }

                    _bestPitchSampleCount++;

                    // Fast confirmation once we have 2 consistent confident detections or match expected pitch cleanly
                    int targetIdx = _soundingOrderIndices[_cursorOrderPos];
                    int expectedMidi = _expectedMidiLowToHigh[targetIdx]!.Value;
                    double targetHz = GuitarNoteFrequencies.MidiToFrequency(expectedMidi);
                    double centsFromExpected = 1200.0 * Math.Log2(pitch.FrequencyHz / targetHz);

                    if (Math.Abs(centsFromExpected) <= CentsTolerance || _bestPitchSampleCount >= 2)
                    {
                        FinalizePendingString(sampleRate);
                        return GetState();
                    }
                }

                if (elapsedSinceOnset >= timeoutSamples)
                {
                    FinalizePendingString(sampleRate);
                }
            }
        }

        return GetState();
    }

    /// <summary>
    /// Marks any remaining <see cref="ArpeggioStringStatus.Pending"/> strings as <see cref="ArpeggioStringStatus.MutedOrMissing"/>.
    /// Useful when the user finishes strumming early.
    /// </summary>
    public ArpeggioCheckState FinalizeIncomplete()
    {
        if (_awaitingPitchAfterOnset && !IsComplete)
        {
            // Flush any captured pitch before marking remaining strings missing
            FinalizePendingString(48000);
        }

        while (_cursorOrderPos < _soundingOrderIndices.Count)
        {
            int idx = _soundingOrderIndices[_cursorOrderPos++];
            _results[idx] = _results[idx] with { Status = ArpeggioStringStatus.MutedOrMissing };
        }

        _awaitingPitchAfterOnset = false;
        return GetState();
    }

    public ArpeggioCheckState GetState()
    {
        int cleanCount = 0;
        foreach (int idx in _soundingOrderIndices)
        {
            if (_results[idx].Status == ArpeggioStringStatus.Clean)
            {
                cleanCount++;
            }
        }

        int currentActive = !IsComplete
            ? 6 - _soundingOrderIndices[_cursorOrderPos]
            : 0;

        bool complete = IsComplete;
        bool success = complete && cleanCount == _soundingOrderIndices.Count;

        return new ArpeggioCheckState(
            ChordName,
            [.. _results],
            currentActive,
            complete,
            success,
            cleanCount,
            _soundingOrderIndices.Count);
    }

    private void FinalizePendingString(int _)
    {
        _awaitingPitchAfterOnset = false;
        if (IsComplete)
        {
            return;
        }

        int targetIdx = _soundingOrderIndices[_cursorOrderPos];
        int expectedMidi = _expectedMidiLowToHigh[targetIdx]!.Value;
        double expectedHz = GuitarNoteFrequencies.MidiToFrequency(expectedMidi);

        if (!_bestPitchForPendingOnset.HasPitch || _bestPitchForPendingOnset.Confidence < MinimumPitchConfidence)
        {
            _results[targetIdx] = _results[targetIdx] with
            {
                Status = ArpeggioStringStatus.MutedOrMissing,
                Confidence = _bestPitchForPendingOnset.Confidence
            };
            _cursorOrderPos++;
            return;
        }

        double centsErr = 1200.0 * Math.Log2(_bestPitchForPendingOnset.FrequencyHz / expectedHz);
        if (Math.Abs(centsErr) <= CentsTolerance)
        {
            _results[targetIdx] = _results[targetIdx] with
            {
                Status = ArpeggioStringStatus.Clean,
                DetectedMidiNote = _bestPitchForPendingOnset.MidiNote,
                DetectedNoteName = _bestPitchForPendingOnset.NoteName,
                CentsError = (float)centsErr,
                Confidence = _bestPitchForPendingOnset.Confidence
            };
            _cursorOrderPos++;
            return;
        }

        // Lookahead: check if the user accidentally skipped the current string and cleanly played the next one
        if (AllowSkippedStringLookahead && _cursorOrderPos + 1 < _soundingOrderIndices.Count)
        {
            int nextIdx = _soundingOrderIndices[_cursorOrderPos + 1];
            int nextExpectedMidi = _expectedMidiLowToHigh[nextIdx]!.Value;
            double nextHz = GuitarNoteFrequencies.MidiToFrequency(nextExpectedMidi);
            double nextCents = 1200.0 * Math.Log2(_bestPitchForPendingOnset.FrequencyHz / nextHz);
            if (Math.Abs(nextCents) <= CentsTolerance)
            {
                _results[targetIdx] = _results[targetIdx] with { Status = ArpeggioStringStatus.MutedOrMissing };
                _results[nextIdx] = _results[nextIdx] with
                {
                    Status = ArpeggioStringStatus.Clean,
                    DetectedMidiNote = _bestPitchForPendingOnset.MidiNote,
                    DetectedNoteName = _bestPitchForPendingOnset.NoteName,
                    CentsError = (float)nextCents,
                    Confidence = _bestPitchForPendingOnset.Confidence
                };
                _cursorOrderPos += 2;
                return;
            }
        }

        _results[targetIdx] = _results[targetIdx] with
        {
            Status = ArpeggioStringStatus.WrongNote,
            DetectedMidiNote = _bestPitchForPendingOnset.MidiNote,
            DetectedNoteName = _bestPitchForPendingOnset.NoteName,
            CentsError = (float)centsErr,
            Confidence = _bestPitchForPendingOnset.Confidence
        };
        _cursorOrderPos++;
    }

    private void CopyTailFromRing(int length)
    {
        int start = (_ringWriteIndex - length + _ringBuffer.Length) % _ringBuffer.Length;
        int firstPart = Math.Min(length, _ringBuffer.Length - start);
        _ringBuffer.AsSpan(start, firstPart).CopyTo(_analysisWindow.AsSpan(0, firstPart));
        if (firstPart < length)
        {
            _ringBuffer.AsSpan(0, length - firstPart).CopyTo(_analysisWindow.AsSpan(firstPart, length - firstPart));
        }
    }
}
