using System.Buffers;

namespace VoidGuitar.Audio;

public enum ChordVerificationMode
{
    Fast = 0,
    Strict = 1
}

public enum ChordRecognitionStatus
{
    NoSignal = 0,
    LowConfidence = 1,
    WrongChord = 2,
    Confirmed = 3
}

public readonly record struct ChordRecognitionResult(
    ChordRecognitionStatus Status,
    string? ExpectedChordName,
    string? RecognizedChordName,
    float Confidence,
    float CosineSimilarity,
    bool IsFreshConfirmation,
    bool SustainGuardActive,
    bool IsNewOnset,
    int DetectedBassPitchClass,
    string Reason);

/// <summary>
/// Polyphonic chord verifier and classifier supporting Fast and Strict modes,
/// onset-aware sustain guard, bass note verification, and muted-string checks.
/// </summary>
public sealed class ChordRecognitionEngine
{
    private readonly ChromaFeatureExtractor _chromaExtractor;
    private readonly SpectralFluxOnsetDetector _onsetDetector;
    private readonly IReadOnlyList<ChordRecognitionTarget> _catalog;
    private readonly float[] _ringBuffer;
    private readonly float[] _linearBuffer;

    private int _ringWriteIndex;
    private int _samplesFilled;
    private string? _confirmedTargetName;
    private bool _sustainGuardEngaged;

    public ChordRecognitionEngine(
        int fftSize = 8192,
        IReadOnlyList<ChordRecognitionTarget>? catalog = null,
        NoiseFloorCalibrator? noiseGate = null,
        MetronomeBlankingWindow? blankingWindow = null)
    {
        _chromaExtractor = new ChromaFeatureExtractor(fftSize);
        _onsetDetector = new SpectralFluxOnsetDetector(
            fftSize: 1024,
            hopSize: 512,
            noiseGate: noiseGate,
            blankingWindow: blankingWindow);
        _catalog = catalog ?? [.. ChordRecognitionCatalog.All];
        _ringBuffer = new float[fftSize];
        _linearBuffer = new float[fftSize];
    }

    public int FftSize => _chromaExtractor.FftSize;
    public NoiseFloorCalibrator? NoiseGate
    {
        get => _onsetDetector.NoiseGate;
        set
        {
            _onsetDetector.NoiseGate = value;
            if (value is not null)
            {
                _chromaExtractor.NoiseGateDb = value.NoiseGateDb;
            }
        }
    }

    public MetronomeBlankingWindow? BlankingWindow
    {
        get => _onsetDetector.BlankingWindow;
        set => _onsetDetector.BlankingWindow = value;
    }

    public float NoiseGateDb
    {
        get => _chromaExtractor.NoiseGateDb;
        set
        {
            _chromaExtractor.NoiseGateDb = value;
            _onsetDetector.FallbackNoiseGateDb = value;
        }
    }

    public float FastConfidenceThreshold { get; set; } = 0.68f;
    public float StrictConfidenceThreshold { get; set; } = 0.74f;
    public float MinimumSpectralClarity { get; set; } = 0.28f;
    public float MinimumPeakSnr { get; set; } = 3.2f;
    public float StrictMinQualityEnergy { get; set; } = 0.14f;
    public float StrictMaxMutedStringRatio { get; set; } = 0.35f;

    public void Reset()
    {
        Array.Clear(_ringBuffer);
        _ringWriteIndex = 0;
        _samplesFilled = 0;
        _confirmedTargetName = null;
        _sustainGuardEngaged = false;
        _onsetDetector.Reset();
    }

    /// <summary>
    /// Clears only the sustain guard (e.g., when advancing to the next chord in a transition drill).
    /// </summary>
    public void ResetSustainGuard()
    {
        _confirmedTargetName = null;
        _sustainGuardEngaged = false;
    }

    /// <summary>
    /// Evaluates a single audio window statelessly against <paramref name="target"/>.
    /// </summary>
    public ChordRecognitionResult EvaluateWindow(
        ReadOnlySpan<float> windowSamples,
        int sampleRate,
        ChordRecognitionTarget target,
        ChordVerificationMode mode = ChordVerificationMode.Fast)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (NoiseGate is not null)
        {
            _chromaExtractor.NoiseGateDb = NoiseGate.NoiseGateDb;
        }

        Span<float> chroma = stackalloc float[12];
        float[] spectrumArr = ArrayPool<float>.Shared.Rent(_chromaExtractor.SpectrumLength);

        try
        {
            Span<float> spectrum = spectrumArr.AsSpan(0, _chromaExtractor.SpectrumLength);
            ChromaAnalysisResult analysis = _chromaExtractor.Extract(windowSamples, sampleRate, chroma, spectrum);

            if (!analysis.HasSignal)
            {
                return new ChordRecognitionResult(
                    ChordRecognitionStatus.NoSignal,
                    target.Name,
                    null,
                    0f,
                    0f,
                    false,
                    false,
                    false,
                    -1,
                    "Below noise gate");
            }

            if (analysis.PeakSnr < MinimumPeakSnr || analysis.SpectralClarity < MinimumSpectralClarity)
            {
                float lowConf = Math.Clamp(analysis.SpectralClarity * 0.6f, 0f, 0.45f);
                return new ChordRecognitionResult(
                    ChordRecognitionStatus.LowConfidence,
                    target.Name,
                    null,
                    lowConf,
                    0f,
                    false,
                    false,
                    false,
                    analysis.DetectedBassPitchClass,
                    "Weak or noisy signal");
            }

            // Evaluate target similarity and catalog competition
            float targetCosine = ComputeCosineSimilarity(chroma, target);
            float targetScore = ComputeCompositeScore(chroma, target, analysis.DetectedBassPitchClass, analysis.BassConfidence);

            string? bestCatalogName = null;
            float bestCatalogScore = float.NegativeInfinity;
            float secondBestScore = float.NegativeInfinity;

            for (int i = 0; i < _catalog.Count; i++)
            {
                ChordRecognitionTarget candidate = _catalog[i];
                float score = string.Equals(candidate.Name, target.Name, StringComparison.OrdinalIgnoreCase)
                    ? targetScore
                    : ComputeCompositeScore(chroma, candidate, analysis.DetectedBassPitchClass, analysis.BassConfidence);

                if (score > bestCatalogScore)
                {
                    secondBestScore = bestCatalogScore;
                    bestCatalogScore = score;
                    bestCatalogName = candidate.Name;
                }
                else if (score > secondBestScore)
                {
                    secondBestScore = score;
                }
            }

            float confidence = ComputeConfidence(targetScore, analysis.SpectralClarity);

            if (bestCatalogScore < 0.58f || analysis.SpectralClarity < 0.34f)
            {
                return new ChordRecognitionResult(
                    ChordRecognitionStatus.LowConfidence,
                    target.Name,
                    bestCatalogName,
                    Math.Clamp(confidence * 0.7f, 0f, 0.54f),
                    targetCosine,
                    false,
                    false,
                    false,
                    analysis.DetectedBassPitchClass,
                    "Ambiguous or noisy signal");
            }

            // Check forbidden pitch class dominance (e.g. A played when Am expected, or vice versa)
            if (!CheckQualityAndForbidden(chroma, target, mode, out string? qualityFailureReason))
            {
                return new ChordRecognitionResult(
                    ChordRecognitionStatus.WrongChord,
                    target.Name,
                    bestCatalogName,
                    Math.Clamp(bestCatalogScore * analysis.SpectralClarity, 0f, 1f),
                    targetCosine,
                    false,
                    false,
                    false,
                    analysis.DetectedBassPitchClass,
                    qualityFailureReason ?? "Quality mismatch");
            }

            // Strict mode checks: bass note + muted open strings
            if (mode == ChordVerificationMode.Strict)
            {
                if (target.BassPitchClass >= 0
                    && analysis.BassConfidence >= 0.45f
                    && analysis.DetectedBassPitchClass >= 0
                    && analysis.DetectedBassPitchClass != target.BassPitchClass
                    && chroma[target.BassPitchClass] < 0.35f)
                {
                    return new ChordRecognitionResult(
                        ChordRecognitionStatus.WrongChord,
                        target.Name,
                        bestCatalogName,
                        confidence,
                        targetCosine,
                        false,
                        false,
                        false,
                        analysis.DetectedBassPitchClass,
                        "Wrong bass note");
                }

                if (HasProminentMutedString(spectrum, sampleRate, target))
                {
                    return new ChordRecognitionResult(
                        ChordRecognitionStatus.WrongChord,
                        target.Name,
                        bestCatalogName,
                        confidence,
                        targetCosine,
                        false,
                        false,
                        false,
                        analysis.DetectedBassPitchClass,
                        "Muted string ringing");
                }
            }

            // Check if a different chord from the catalog is decisively stronger
            bool rivalIsDecisivelyStronger = bestCatalogName is not null
                && !string.Equals(bestCatalogName, target.Name, StringComparison.OrdinalIgnoreCase)
                && bestCatalogScore > targetScore + 0.08f
                && bestCatalogScore >= 0.72f;

            if (rivalIsDecisivelyStronger)
            {
                return new ChordRecognitionResult(
                    ChordRecognitionStatus.WrongChord,
                    target.Name,
                    bestCatalogName,
                    Math.Clamp(bestCatalogScore, 0f, 1f),
                    targetCosine,
                    false,
                    false,
                    false,
                    analysis.DetectedBassPitchClass,
                    $"Detected {bestCatalogName} instead of {target.Name}");
            }

            float threshold = mode == ChordVerificationMode.Strict ? StrictConfidenceThreshold : FastConfidenceThreshold;
            if (targetScore < threshold || confidence < 0.55f)
            {
                return new ChordRecognitionResult(
                    ChordRecognitionStatus.LowConfidence,
                    target.Name,
                    bestCatalogName,
                    confidence,
                    targetCosine,
                    false,
                    false,
                    false,
                    analysis.DetectedBassPitchClass,
                    "Confidence below threshold");
            }

            return new ChordRecognitionResult(
                ChordRecognitionStatus.Confirmed,
                target.Name,
                target.Name,
                confidence,
                targetCosine,
                true,
                false,
                false,
                analysis.DetectedBassPitchClass,
                "Confirmed");
        }
        finally
        {
            ArrayPool<float>.Shared.Return(spectrumArr);
        }
    }

    /// <summary>
    /// Classifies the played chord blindly against the configured catalog.
    /// </summary>
    public ChordRecognitionResult ClassifyWindow(
        ReadOnlySpan<float> windowSamples,
        int sampleRate,
        ChordVerificationMode mode = ChordVerificationMode.Fast)
    {
        if (_catalog.Count == 0)
        {
            return new ChordRecognitionResult(
                ChordRecognitionStatus.LowConfidence, null, null, 0f, 0f, false, false, false, -1, "Empty catalog");
        }

        Span<float> chroma = stackalloc float[12];
        ChromaAnalysisResult analysis = _chromaExtractor.Extract(windowSamples, sampleRate, chroma);
        if (!analysis.HasSignal)
        {
            return new ChordRecognitionResult(
                ChordRecognitionStatus.NoSignal, null, null, 0f, 0f, false, false, false, -1, "Below noise gate");
        }

        if (analysis.PeakSnr < MinimumPeakSnr || analysis.SpectralClarity < MinimumSpectralClarity)
        {
            return new ChordRecognitionResult(
                ChordRecognitionStatus.LowConfidence, null, null, analysis.SpectralClarity * 0.5f, 0f, false, false, false, analysis.DetectedBassPitchClass, "Weak or noisy signal");
        }

        ChordRecognitionTarget? bestTarget = null;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < _catalog.Count; i++)
        {
            float score = ComputeCompositeScore(chroma, _catalog[i], analysis.DetectedBassPitchClass, analysis.BassConfidence);
            if (score > bestScore)
            {
                bestScore = score;
                bestTarget = _catalog[i];
            }
        }

        if (bestTarget is null)
        {
            return new ChordRecognitionResult(
                ChordRecognitionStatus.LowConfidence, null, null, 0f, 0f, false, false, false, analysis.DetectedBassPitchClass, "No match");
        }

        return EvaluateWindow(windowSamples, sampleRate, bestTarget, mode);
    }

    /// <summary>
    /// Processes a streaming audio frame using an internal sliding window, onset detector, and sustain guard.
    /// Once a chord is confirmed, subsequent frames on the same sustained strum set <see cref="ChordRecognitionResult.SustainGuardActive"/>
    /// to true and <see cref="ChordRecognitionResult.IsFreshConfirmation"/> to false until a new onset occurs or target changes.
    /// </summary>
    public ChordRecognitionResult ProcessFrame(
        ReadOnlySpan<float> frameSamples,
        int sampleRate,
        ChordRecognitionTarget target,
        ChordVerificationMode mode = ChordVerificationMode.Fast,
        long frameStartSample = -1)
    {
        ArgumentNullException.ThrowIfNull(target);

        OnsetDetectionResult onset = _onsetDetector.ProcessFrame(frameSamples, sampleRate, frameStartSample);
        if (onset.IsOnset)
        {
            _sustainGuardEngaged = false;
        }

        if (!string.Equals(_confirmedTargetName, target.Name, StringComparison.OrdinalIgnoreCase))
        {
            _confirmedTargetName = null;
            _sustainGuardEngaged = false;
        }

        for (int i = 0; i < frameSamples.Length; i++)
        {
            _ringBuffer[_ringWriteIndex] = frameSamples[i];
            _ringWriteIndex = (_ringWriteIndex + 1) % _ringBuffer.Length;
            if (_samplesFilled < _ringBuffer.Length)
            {
                _samplesFilled++;
            }
        }

        if (_samplesFilled < Math.Min(_ringBuffer.Length, 4096))
        {
            return new ChordRecognitionResult(
                ChordRecognitionStatus.LowConfidence,
                target.Name,
                null,
                0f,
                0f,
                false,
                _sustainGuardEngaged,
                onset.IsOnset,
                -1,
                "Buffering window");
        }

        int tailCount = _ringBuffer.Length - _ringWriteIndex;
        _ringBuffer.AsSpan(_ringWriteIndex, tailCount).CopyTo(_linearBuffer.AsSpan(0, tailCount));
        if (_ringWriteIndex > 0)
        {
            _ringBuffer.AsSpan(0, _ringWriteIndex).CopyTo(_linearBuffer.AsSpan(tailCount, _ringWriteIndex));
        }

        ChordRecognitionResult eval = EvaluateWindow(_linearBuffer.AsSpan(_ringBuffer.Length - _samplesFilled), sampleRate, target, mode);
        if (eval.Status == ChordRecognitionStatus.NoSignal)
        {
            _sustainGuardEngaged = false;
            _confirmedTargetName = null;
            return eval with { IsNewOnset = onset.IsOnset };
        }

        if (eval.Status == ChordRecognitionStatus.Confirmed)
        {
            bool isFresh = !_sustainGuardEngaged;
            _sustainGuardEngaged = true;
            _confirmedTargetName = target.Name;
            return eval with
            {
                IsFreshConfirmation = isFresh,
                SustainGuardActive = !isFresh,
                IsNewOnset = onset.IsOnset
            };
        }

        return eval with
        {
            IsFreshConfirmation = false,
            SustainGuardActive = _sustainGuardEngaged,
            IsNewOnset = onset.IsOnset
        };
    }

    private static float ComputeCosineSimilarity(ReadOnlySpan<float> normalizedChroma, ChordRecognitionTarget target)
    {
        Span<float> template = stackalloc float[12];
        int activeCount = 0;

        for (int pc = 0; pc < 12; pc++)
        {
            if ((target.RequiredPitchClassMask & (1 << pc)) != 0)
            {
                float weight = 1.0f;
                if (pc == target.EffectiveRootPitchClass)
                {
                    weight = 1.18f;
                }
                else if ((target.QualityPitchClassMask & (1 << pc)) != 0)
                {
                    weight = 1.12f;
                }

                template[pc] = weight;
                activeCount++;
            }
        }

        if (activeCount == 0)
        {
            return 0f;
        }

        float templateNormSq = 0f;
        float dot = 0f;
        for (int pc = 0; pc < 12; pc++)
        {
            float t = template[pc];
            templateNormSq += t * t;
            dot += normalizedChroma[pc] * t;
        }

        return dot / MathF.Sqrt(templateNormSq);
    }

    private static float ComputeCompositeScore(
        ReadOnlySpan<float> normalizedChroma,
        ChordRecognitionTarget target,
        int detectedBassPc,
        float bassConfidence)
    {
        float cosine = ComputeCosineSimilarity(normalizedChroma, target);

        float bassBonus = 0f;
        if (target.BassPitchClass >= 0 && detectedBassPc >= 0)
        {
            if (detectedBassPc == target.BassPitchClass)
            {
                bassBonus = 0.08f * bassConfidence;
            }
            else if (bassConfidence >= 0.45f)
            {
                bassBonus = -0.08f * bassConfidence;
            }
        }

        float forbiddenPenalty = 0f;
        if (target.ForbiddenPitchClassMask != 0)
        {
            for (int pc = 0; pc < 12; pc++)
            {
                if ((target.ForbiddenPitchClassMask & (1 << pc)) != 0)
                {
                    // Adjacent bins leak into several pitch classes on short FFT windows.
                    const float LEAKAGE_FLOOR = 0.18f;
                    forbiddenPenalty = Math.Max(forbiddenPenalty, (normalizedChroma[pc] - LEAKAGE_FLOOR) * 0.25f);
                }
            }
        }

        return Math.Clamp(cosine + bassBonus - forbiddenPenalty, 0f, 1.1f);
    }

    private bool CheckQualityAndForbidden(
        ReadOnlySpan<float> chroma,
        ChordRecognitionTarget target,
        ChordVerificationMode mode,
        out string? failureReason)
    {
        failureReason = null;

        // Quality vs forbidden direct comparison (catches major vs minor 3rd reliably in both Fast & Strict)
        if (target.QualityPitchClassMask != 0)
        {
            float minQualityEnergy = float.MaxValue;
            float maxQualityEnergy = 0f;
            for (int pc = 0; pc < 12; pc++)
            {
                if ((target.QualityPitchClassMask & (1 << pc)) != 0)
                {
                    float e = chroma[pc];
                    if (e < minQualityEnergy)
                    {
                        minQualityEnergy = e;
                    }

                    if (e > maxQualityEnergy)
                    {
                        maxQualityEnergy = e;
                    }
                }
            }

            float maxForbiddenEnergy = 0f;
            for (int pc = 0; pc < 12; pc++)
            {
                if ((target.ForbiddenPitchClassMask & (1 << pc)) != 0 && chroma[pc] > maxForbiddenEnergy)
                {
                    maxForbiddenEnergy = chroma[pc];
                }
            }

            if (maxForbiddenEnergy > minQualityEnergy * 1.15f && maxForbiddenEnergy >= 0.22f)
            {
                failureReason = "Conflicting chord quality tone detected";
                return false;
            }

            if (mode == ChordVerificationMode.Strict && minQualityEnergy < StrictMinQualityEnergy)
            {
                failureReason = "Missing required quality tone";
                return false;
            }
        }

        if (mode == ChordVerificationMode.Strict)
        {
            for (int pc = 0; pc < 12; pc++)
            {
                if ((target.RequiredPitchClassMask & (1 << pc)) != 0 && chroma[pc] < 0.10f)
                {
                    failureReason = $"Missing chord tone {GuitarNoteFrequencies.PitchClassName(pc)}";
                    return false;
                }
            }
        }

        return true;
    }

    private bool HasProminentMutedString(ReadOnlySpan<float> spectrum, int sampleRate, ChordRecognitionTarget target)
    {
        if (target.MutedStringFrequenciesHz.Count == 0)
        {
            return false;
        }

        // Measure max spectral peak across the fundamental region of active notes
        int minBin = Math.Max(1, (int)Math.Floor(75.0 * _chromaExtractor.FftSize / sampleRate));
        int maxBin = Math.Min(spectrum.Length - 1, (int)Math.Ceiling(450.0 * _chromaExtractor.FftSize / sampleRate));
        float referencePeak = 0f;
        for (int k = minBin; k <= maxBin; k++)
        {
            if (spectrum[k] > referencePeak)
            {
                referencePeak = spectrum[k];
            }
        }

        if (referencePeak <= 1e-6f)
        {
            return false;
        }

        for (int i = 0; i < target.MutedStringFrequenciesHz.Count; i++)
        {
            double mutedHz = target.MutedStringFrequenciesHz[i];
            int centerBin = (int)Math.Round(mutedHz * _chromaExtractor.FftSize / sampleRate);
            float localPeak = 0f;
            for (int b = Math.Max(1, centerBin - 1); b <= Math.Min(spectrum.Length - 1, centerBin + 1); b++)
            {
                if (spectrum[b] > localPeak)
                {
                    localPeak = spectrum[b];
                }
            }

            if (localPeak >= referencePeak * StrictMaxMutedStringRatio)
            {
                return true;
            }
        }

        return false;
    }

    private static float ComputeConfidence(float compositeScore, float spectralClarity)
    {
        float normalizedScore = Math.Clamp(compositeScore, 0f, 1f);
        return Math.Clamp(0.75f * normalizedScore + 0.25f * spectralClarity, 0f, 1f);
    }
}
