using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Core.Training;

public sealed class ChordTransitionTrainerOptions
{
    public Guid UserId { get; init; }
    public TransitionTrainerMode Mode { get; init; } = TransitionTrainerMode.Sequence;
    public IReadOnlyList<string>? SequenceChordIds { get; init; }
    public string? PairChordAId { get; init; }
    public string? PairChordBId { get; init; }
    public PairDirectionMode PairDirection { get; init; } = PairDirectionMode.Alternating;
    public int BeatsPerChord { get; init; } = 4;
    public int InitialBpm { get; init; } = 60;
    public int MinBpm { get; init; } = 30;
    public int MaxBpm { get; init; } = 220;
    public int BpmStep { get; init; } = 5;
    public bool AutoAdjustBpm { get; init; } = true;
    public bool AutoApplySuggestedBpm { get; init; }
    public double DspWindowCompensationMs { get; init; } = 46.0;
    public double RhythmOnTimeToleranceMs { get; init; } = 120.0;
    public ChordVerificationMode VerificationMode { get; init; } = ChordVerificationMode.Fast;
    public IReadOnlyList<Chord>? AvailableChords { get; init; }
    public IReadOnlyCollection<string>? ActiveSongChordIds { get; init; }
    public int? RandomSeed { get; init; }
}

public sealed class TransitionPromptState
{
    public Chord? PreviousChord { get; init; }
    public required Chord CurrentChord { get; init; }
    public required ChordShape CurrentShape { get; init; }
    public Chord? NextChord { get; init; }
    public bool IsMeasuredTransition { get; init; }
    public int CurrentBpm { get; init; }
    public int BeatsPerChord { get; init; }
    public IReadOnlyList<StringFretFinger> AnchorFingers { get; init; } = [];
    public IReadOnlyList<StringFretFinger> GuideFingers { get; init; } = [];
}

public sealed class TransitionEvaluationResult
{
    public TransitionDetectionStatus DetectionStatus { get; init; }
    public bool AdvancedToNextChord { get; init; }
    public bool RecordedAsTransition { get; init; }
    public bool ShouldOfferShapeHint { get; init; }
    public bool ShouldSuggestRetryOrManual { get; init; }
    public double RawElapsedMs { get; init; }
    public double DspCompensationAppliedMs { get; init; }
    public double CompensatedTransitionTimeMs { get; init; }
    public int? RhythmOffsetMs { get; init; }
    public BpmAdjustmentDirection BpmSuggestionDirection { get; init; }
    public int SuggestedBpm { get; init; }
    public ChordTransitionSkill? UpdatedPairSkill { get; init; }
    public double PairAverageTransitionTimeMs { get; init; }
    public PracticeAttempt? Attempt { get; init; }
    public required TransitionPromptState PromptState { get; init; }
    public string Message { get; init; } = string.Empty;
}

/// <summary>
/// Stateful training engine for chord transitions (Spec 5.1-5.7, T2.3):
/// supports Free, SpecificPair (A->B / B->A / A<->B), Sequence, MetronomePaced, and Adaptive modes,
/// strict directed pair metrics, DSP latency compensation, non-penalizing LowConfidence, and BPM auto-adjust.
/// </summary>
public sealed class ChordTransitionTrainerEngine
{
    private const int AutoIncreaseRequiredStreak = 4;
    private const int AutoDecreaseRequiredStreak = 2;

    private readonly ChordTransitionTrainerOptions _options;
    private readonly Dictionary<string, Chord> _chordsById;
    private readonly Dictionary<(string From, string To), ChordTransitionSkill> _skillsByPair;
    private readonly Dictionary<(string From, string To), List<double>> _transitionTimesByPair;
    private readonly List<string> _plannedChain;
    private readonly List<PracticeAttempt> _attempts = [];
    private readonly Random _random;

    private int _chainIndex;
    private bool _drillDirectedPairs;
    private int _consecutiveCleanMetronomeTransitions;
    private int _consecutiveStruggleMetronomeTransitions;
    private string? _queuedFreeNextChordId;
    private bool _isMeasuredTransition;
    private Chord? _previousChord;
    private Chord _currentChord;
    private Chord _nextChord;

    public PracticeSession Session { get; }
    public TransitionTrainerMode Mode => _options.Mode;
    public int CurrentBpm { get; private set; }
    public bool AutoAdjustBpm { get; set; }
    public IReadOnlyList<PracticeAttempt> Attempts => _attempts;

    public ChordTransitionTrainerEngine(
        ChordTransitionTrainerOptions options,
        IEnumerable<ChordTransitionSkill>? existingSkills = null,
        IReadOnlyList<TransitionSample>? history = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _random = options.RandomSeed.HasValue ? new Random(options.RandomSeed.Value) : Random.Shared;

        var catalog = options.AvailableChords is { Count: > 0 }
            ? options.AvailableChords
            : DefaultChordCatalog.All;

        _chordsById = catalog
            .Where(c => c.Shapes.Count > 0)
            .ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        _skillsByPair = new Dictionary<(string From, string To), ChordTransitionSkill>();
        _transitionTimesByPair = new Dictionary<(string From, string To), List<double>>();

        if (history is not null)
        {
            foreach (TransitionSample sample in history)
            {
                (string From, string To) pair = NormalizeKey(sample.FromChordId, sample.ToChordId);
                if (!_transitionTimesByPair.TryGetValue(pair, out List<double>? samples))
                {
                    samples = [];
                    _transitionTimesByPair.Add(pair, samples);
                }

                samples.Add(sample.Milliseconds);
            }
        }

        if (existingSkills is not null)
        {
            foreach (var skill in existingSkills)
            {
                var key = NormalizeKey(skill.FromChordId, skill.ToChordId);
                _skillsByPair[key] = skill;
                if (skill.MedianTransitionTimeMs > 0 && !_transitionTimesByPair.ContainsKey(key))
                {
                    _transitionTimesByPair[key] = Enumerable.Repeat(skill.MedianTransitionTimeMs, Math.Clamp(skill.SuccessfulAttempts, 1, 1000)).ToList();
                }
            }
        }

        CurrentBpm = Math.Clamp(options.InitialBpm, options.MinBpm, options.MaxBpm);
        AutoAdjustBpm = options.AutoAdjustBpm;

        _plannedChain = BuildInitialChain();
        if (_plannedChain.Count < 2)
        {
            throw new InvalidOperationException("Transition trainer requires at least 2 chords.");
        }

        _previousChord = null;
        _currentChord = ResolveChord(_plannedChain[0]);
        _nextChord = ResolveChord(_plannedChain[1 % _plannedChain.Count]);
        _chainIndex = 0;
        _isMeasuredTransition = false;

        Session = new PracticeSession
        {
            Id = Guid.NewGuid(),
            UserId = options.UserId,
            ModuleType = PracticeModuleType.Transitions,
            ModeName = options.Mode.ToString(),
            StartedAtUtc = DateTimeOffset.UtcNow
        };
    }

    public IReadOnlyDictionary<(string From, string To), ChordTransitionSkill> PairSkills => _skillsByPair;

    public TransitionPromptState GetPromptState()
    {
        var currentShape = _currentChord.PrimaryShape!;
        var prevShape = _previousChord?.PrimaryShape;

        return new TransitionPromptState
        {
            PreviousChord = _previousChord,
            CurrentChord = _currentChord,
            CurrentShape = currentShape,
            NextChord = _nextChord,
            IsMeasuredTransition = _isMeasuredTransition,
            CurrentBpm = CurrentBpm,
            BeatsPerChord = _options.BeatsPerChord,
            AnchorFingers = prevShape is not null ? prevShape.GetAnchorFingersTo(currentShape) : [],
            GuideFingers = prevShape is not null ? prevShape.GetGuideFingersTo(currentShape) : []
        };
    }

    /// <summary>
    /// Allows the UI/user in <see cref="TransitionTrainerMode.Free"/> mode to choose the next chord on the fly.
    /// </summary>
    public void QueueNextChordInFreeMode(string chordId)
    {
        if (!_chordsById.ContainsKey(chordId))
        {
            throw new ArgumentException($"Unknown chord '{chordId}'.", nameof(chordId));
        }

        _queuedFreeNextChordId = chordId;
        _nextChord = ResolveChord(chordId);
    }

    public void SetBpm(int bpm)
    {
        CurrentBpm = Math.Clamp(bpm, _options.MinBpm, _options.MaxBpm);
        _consecutiveCleanMetronomeTransitions = 0;
        _consecutiveStruggleMetronomeTransitions = 0;
    }

    public double GetPairAverageTransitionTimeMs(string fromChordId, string toChordId)
    {
        var key = NormalizeKey(fromChordId, toChordId);
        return _transitionTimesByPair.TryGetValue(key, out var list) && list.Count > 0
            ? list.Average()
            : 0.0;
    }

    /// <summary>
    /// Processes an audio recognition or manual confirmation event for the current target chord.
    /// </summary>
    public TransitionEvaluationResult ProcessDetection(
        TransitionDetectionStatus status,
        double rawElapsedMs,
        VerificationMethod verificationMethod = VerificationMethod.AudioVerified,
        int? rhythmOffsetMs = null,
        double? audioConfidence = null,
        DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        double compensation = verificationMethod == VerificationMethod.AudioVerified ? Math.Max(0.0, _options.DspWindowCompensationMs) : 0;
        var compensatedMs = Math.Max(0.0, rawElapsedMs - compensation);

        // Spec 5.5: LowConfidence and NoSignal NEVER penalize transition skills or count as mistakes.
        if (status is TransitionDetectionStatus.LowConfidence or TransitionDetectionStatus.NoSignal)
        {
            var outcome = status == TransitionDetectionStatus.LowConfidence
                ? AttemptOutcome.LowConfidence
                : AttemptOutcome.NoSignal;

            var neutralAttempt = new PracticeAttempt
            {
                Id = Guid.NewGuid(),
                UserId = _options.UserId,
                PracticeSessionId = Session.Id,
                ModuleType = PracticeModuleType.Transitions,
                SubMode = _options.Mode.ToString(),
                TargetChordId = _currentChord.Id,
                FromChordId = _isMeasuredTransition ? _previousChord?.Id : null,
                ToChordId = _isMeasuredTransition ? _currentChord.Id : null,
                Outcome = outcome,
                VerificationMethod = verificationMethod,
                ResponseTimeMs = Math.Max(0, (int)Math.Round(rawElapsedMs)),
                Bpm = _options.Mode == TransitionTrainerMode.MetronomePaced ? CurrentBpm : null,
                AudioConfidence = audioConfidence,
                CreatedAtUtc = now
            };
            _attempts.Add(neutralAttempt);

            return new TransitionEvaluationResult
            {
                DetectionStatus = status,
                AdvancedToNextChord = false,
                RecordedAsTransition = false,
                ShouldOfferShapeHint = false,
                ShouldSuggestRetryOrManual = true,
                RawElapsedMs = rawElapsedMs,
                DspCompensationAppliedMs = compensation,
                CompensatedTransitionTimeMs = compensatedMs,
                RhythmOffsetMs = rhythmOffsetMs,
                BpmSuggestionDirection = BpmAdjustmentDirection.None,
                SuggestedBpm = CurrentBpm,
                Attempt = neutralAttempt,
                PromptState = GetPromptState(),
                Message = status == TransitionDetectionStatus.LowConfidence
                    ? "Низкая уверенность распознавания — ошибка не засчитана, повторите удар или подтвердите вручную."
                    : "Сигнал не обнаружен — проверьте звук или подтвердите вручную."
            };
        }

        // Spec 5.5: WrongChord stays on current chord and offers shape hint.
        if (status == TransitionDetectionStatus.WrongChord)
        {
            ChordTransitionSkill? updatedFailSkill = null;
            var recorded = false;

            if (_isMeasuredTransition && _previousChord is not null)
            {
                updatedFailSkill = GetOrCreatePairSkill(_previousChord.Id, _currentChord.Id);
                updatedFailSkill.TotalAttempts++;
                new SpacedRepetitionScheduler().UpdateTransitionSkill(updatedFailSkill, AttemptOutcome.Incorrect, (int)Math.Round(rawElapsedMs), rhythmOffsetMs, now);
                recorded = true;
            }

            Session.TotalAttempts++;

            var failAttempt = new PracticeAttempt
            {
                Id = Guid.NewGuid(),
                UserId = _options.UserId,
                PracticeSessionId = Session.Id,
                ModuleType = PracticeModuleType.Transitions,
                SubMode = _options.Mode.ToString(),
                TargetChordId = _currentChord.Id,
                FromChordId = _isMeasuredTransition ? _previousChord?.Id : null,
                ToChordId = _isMeasuredTransition ? _currentChord.Id : null,
                Outcome = AttemptOutcome.Incorrect,
                VerificationMethod = verificationMethod,
                ResponseTimeMs = Math.Max(0, (int)Math.Round(rawElapsedMs)),
                Bpm = _options.Mode == TransitionTrainerMode.MetronomePaced ? CurrentBpm : null,
                RhythmOffsetMs = rhythmOffsetMs,
                AudioConfidence = audioConfidence,
                CreatedAtUtc = now
            };
            _attempts.Add(failAttempt);

            var (failDir, failSuggestedBpm) = EvaluateMetronomeAutoAdjust(
                isCleanOnTime: false,
                isFailureOrLate: true);

            return new TransitionEvaluationResult
            {
                DetectionStatus = status,
                AdvancedToNextChord = false,
                RecordedAsTransition = recorded,
                ShouldOfferShapeHint = true,
                ShouldSuggestRetryOrManual = false,
                RawElapsedMs = rawElapsedMs,
                DspCompensationAppliedMs = compensation,
                CompensatedTransitionTimeMs = compensatedMs,
                RhythmOffsetMs = rhythmOffsetMs,
                BpmSuggestionDirection = failDir,
                SuggestedBpm = failSuggestedBpm,
                UpdatedPairSkill = updatedFailSkill,
                PairAverageTransitionTimeMs = updatedFailSkill is not null
                    ? GetPairAverageTransitionTimeMs(updatedFailSkill.FromChordId, updatedFailSkill.ToChordId)
                    : 0.0,
                Attempt = failAttempt,
                PromptState = GetPromptState(),
                Message = $"Сыгран другой аккорд. Ожидается {_currentChord.Symbol} ({_currentChord.RussianName})."
            };
        }

        // Confirmed!
        ChordTransitionSkill? updatedSkill = null;
        var recordedSuccess = false;
        var isOnTime = !rhythmOffsetMs.HasValue || Math.Abs(rhythmOffsetMs.Value) <= _options.RhythmOnTimeToleranceMs;

        if (_isMeasuredTransition && _previousChord is not null)
        {
            updatedSkill = UpdatePairMetricsOnSuccess(
                _previousChord.Id,
                _currentChord.Id,
                compensatedMs,
                verificationMethod,
                isOnTime,
                now);
            new SpacedRepetitionScheduler().UpdateTransitionSkill(updatedSkill, AttemptOutcome.Correct, (int)Math.Round(compensatedMs), rhythmOffsetMs, now);
            recordedSuccess = true;
        }

        Session.TotalAttempts++;
        Session.SuccessfulAttempts++;

        var successAttempt = new PracticeAttempt
        {
            Id = Guid.NewGuid(),
            UserId = _options.UserId,
            PracticeSessionId = Session.Id,
            ModuleType = PracticeModuleType.Transitions,
            SubMode = _options.Mode.ToString(),
            TargetChordId = _currentChord.Id,
            FromChordId = recordedSuccess ? _previousChord!.Id : null,
            ToChordId = recordedSuccess ? _currentChord.Id : null,
            Outcome = AttemptOutcome.Correct,
            VerificationMethod = verificationMethod,
            ResponseTimeMs = Math.Max(0, (int)Math.Round(rawElapsedMs)),
            TransitionTimeMs = recordedSuccess ? (int)Math.Round(compensatedMs) : null,
            Bpm = _options.Mode == TransitionTrainerMode.MetronomePaced ? CurrentBpm : null,
            RhythmOffsetMs = rhythmOffsetMs,
            AudioConfidence = audioConfidence,
            CreatedAtUtc = now
        };
        _attempts.Add(successAttempt);

        var (bpmDir, suggestedBpm) = recordedSuccess
            ? EvaluateMetronomeAutoAdjust(isCleanOnTime: isOnTime, isFailureOrLate: !isOnTime)
            : (BpmAdjustmentDirection.None, CurrentBpm);

        var pairAvg = updatedSkill is not null
            ? GetPairAverageTransitionTimeMs(updatedSkill.FromChordId, updatedSkill.ToChordId)
            : 0.0;

        AdvanceTarget();

        return new TransitionEvaluationResult
        {
            DetectionStatus = TransitionDetectionStatus.Confirmed,
            AdvancedToNextChord = true,
            RecordedAsTransition = recordedSuccess,
            ShouldOfferShapeHint = false,
            ShouldSuggestRetryOrManual = false,
            RawElapsedMs = rawElapsedMs,
            DspCompensationAppliedMs = compensation,
            CompensatedTransitionTimeMs = compensatedMs,
            RhythmOffsetMs = rhythmOffsetMs,
            BpmSuggestionDirection = bpmDir,
            SuggestedBpm = suggestedBpm,
            UpdatedPairSkill = updatedSkill,
            PairAverageTransitionTimeMs = pairAvg,
            Attempt = successAttempt,
            PromptState = GetPromptState(),
            Message = recordedSuccess
                ? $"Переход засчитан за {compensatedMs:F0} мс!"
                : $"Начальный аккорд {_previousChord?.Symbol} подтверждён."
        };
    }

    public PracticeSession FinishSession(DateTimeOffset? endedAtUtc = null)
    {
        Session.EndedAtUtc = endedAtUtc ?? DateTimeOffset.UtcNow;
        Session.ActiveDurationSeconds = Math.Max(0, (int)(Session.EndedAtUtc.Value - Session.StartedAtUtc).TotalSeconds);
        return Session;
    }

    private ChordTransitionSkill UpdatePairMetricsOnSuccess(
        string fromChordId,
        string toChordId,
        double compensatedMs,
        VerificationMethod verificationMethod,
        bool isOnTime,
        DateTimeOffset now)
    {
        var skill = GetOrCreatePairSkill(fromChordId, toChordId);
        var key = NormalizeKey(fromChordId, toChordId);

        if (!_transitionTimesByPair.TryGetValue(key, out var samples))
        {
            samples = [];
            _transitionTimesByPair[key] = samples;
        }

        samples.Add(compensatedMs);

        skill.LastTransitionTimeMs = compensatedMs;
        skill.BestTransitionTimeMs = skill.BestTransitionTimeMs <= 0
            ? compensatedMs
            : Math.Min(skill.BestTransitionTimeMs, compensatedMs);

        skill.TotalAttempts++;
        skill.SuccessfulAttempts++;
        if (verificationMethod == VerificationMethod.AudioVerified)
        {
            skill.AudioVerifiedAttempts++;
        }
        skill.MedianTransitionTimeMs = ComputeMedian(samples);
        skill.LastPracticedAtUtc = now;

        if (_options.Mode == TransitionTrainerMode.MetronomePaced && isOnTime)
        {
            skill.CurrentWorkingBpm = CurrentBpm;
            skill.MaxCleanBpm = Math.Max(skill.MaxCleanBpm, CurrentBpm);
        }

        return skill;
    }

    private (BpmAdjustmentDirection Direction, int SuggestedBpm) EvaluateMetronomeAutoAdjust(
        bool isCleanOnTime,
        bool isFailureOrLate)
    {
        if (_options.Mode != TransitionTrainerMode.MetronomePaced || !AutoAdjustBpm)
        {
            return (BpmAdjustmentDirection.None, CurrentBpm);
        }

        if (isCleanOnTime)
        {
            _consecutiveCleanMetronomeTransitions++;
            _consecutiveStruggleMetronomeTransitions = 0;

            if (_consecutiveCleanMetronomeTransitions >= AutoIncreaseRequiredStreak && CurrentBpm < _options.MaxBpm)
            {
                var nextBpm = Math.Min(_options.MaxBpm, CurrentBpm + _options.BpmStep);
                if (_options.AutoApplySuggestedBpm)
                {
                    CurrentBpm = nextBpm;
                    _consecutiveCleanMetronomeTransitions = 0;
                }

                return (BpmAdjustmentDirection.Increase, nextBpm);
            }

            return (BpmAdjustmentDirection.None, CurrentBpm);
        }

        if (isFailureOrLate)
        {
            _consecutiveCleanMetronomeTransitions = 0;
            _consecutiveStruggleMetronomeTransitions++;

            if (_consecutiveStruggleMetronomeTransitions >= AutoDecreaseRequiredStreak && CurrentBpm > _options.MinBpm)
            {
                var lowerBpm = Math.Max(_options.MinBpm, CurrentBpm - _options.BpmStep);
                if (_options.AutoApplySuggestedBpm)
                {
                    CurrentBpm = lowerBpm;
                    _consecutiveStruggleMetronomeTransitions = 0;
                }

                return (BpmAdjustmentDirection.Decrease, lowerBpm);
            }
        }

        return (BpmAdjustmentDirection.None, CurrentBpm);
    }

    public TransitionPromptState SkipCurrent()
    {
        AdvanceTarget();
        _previousChord = null;
        _isMeasuredTransition = false;
        return GetPromptState();
    }

    private void AdvanceTarget()
    {
        if (_options.Mode == TransitionTrainerMode.Free)
        {
            _previousChord = _currentChord;
            if (!string.IsNullOrWhiteSpace(_queuedFreeNextChordId))
            {
                _currentChord = ResolveChord(_queuedFreeNextChordId);
                _chainIndex = _plannedChain.FindIndex(id => string.Equals(id, _queuedFreeNextChordId, StringComparison.OrdinalIgnoreCase));
                _queuedFreeNextChordId = null;
            }
            else
            {
                _chainIndex = (_chainIndex + 1) % _plannedChain.Count;
                _currentChord = ResolveChord(_plannedChain[_chainIndex]);
            }

            var previewIdx = (_chainIndex + 1) % _plannedChain.Count;
            _nextChord = ResolveChord(_plannedChain[previewIdx]);
            _isMeasuredTransition = true;
            return;
        }

        if (_options.Mode == TransitionTrainerMode.SpecificPair)
        {
            _previousChord = _currentChord;
            _chainIndex = (_chainIndex + 1) % _plannedChain.Count;
            _currentChord = ResolveChord(_plannedChain[_chainIndex]);
            _nextChord = ResolveChord(_plannedChain[(_chainIndex + 1) % _plannedChain.Count]);

            _isMeasuredTransition = _options.PairDirection switch
            {
                // ForwardOnly (A -> B): record only when landing on B (_chainIndex == 1), NOT when resetting back to A (_chainIndex == 0)
                PairDirectionMode.ForwardOnly => _chainIndex == 1,
                // ReverseOnly (B -> A): chain is [B, A], record only when landing on A (_chainIndex == 1)
                PairDirectionMode.ReverseOnly => _chainIndex == 1,
                // Alternating (A <-> B): every shift after establishing the first chord is measured
                _ => true
            };
            return;
        }

        // Sequence, MetronomePaced, Adaptive
        _previousChord = _currentChord;
        _chainIndex = NextChainIndex(_chainIndex);
        _currentChord = ResolveChord(_plannedChain[_chainIndex]);
        _nextChord = ResolveChord(_plannedChain[NextChainIndex(_chainIndex)]);
        _isMeasuredTransition = !_drillDirectedPairs || _chainIndex % 2 == 1;
    }

    private int NextChainIndex(int index)
    {
        int next = (index + 1) % _plannedChain.Count;
        if (_drillDirectedPairs && next % 2 == 0 &&
            string.Equals(_plannedChain[index], _plannedChain[next], StringComparison.OrdinalIgnoreCase))
        {
            return next + 1;
        }

        return next;
    }

    private List<string> BuildInitialChain()
    {
        if (_options.Mode == TransitionTrainerMode.SpecificPair)
        {
            var chordA = _options.PairChordAId ?? "Am";
            var chordB = _options.PairChordBId ?? "C";
            ValidateChordExists(chordA);
            ValidateChordExists(chordB);

            return _options.PairDirection == PairDirectionMode.ReverseOnly
                ? [chordB, chordA]
                : [chordA, chordB];
        }

        if (_options.Mode == TransitionTrainerMode.Adaptive)
        {
            return BuildAdaptiveChain();
        }

        if (_options.SequenceChordIds is { Count: >= 2 })
        {
            foreach (var id in _options.SequenceChordIds)
            {
                ValidateChordExists(id);
            }

            return [.. _options.SequenceChordIds];
        }

        if (_options.Mode == TransitionTrainerMode.Free)
        {
            return _chordsById.Keys
                .OrderBy(_ => _random.Next())
                .Take(Math.Min(8, _chordsById.Count))
                .ToList();
        }

        return ["Am", "C", "G", "D", "Em"];
    }

    private List<string> BuildAdaptiveChain()
    {
        var activeSongSet = _options.ActiveSongChordIds is not null
            ? new HashSet<string>(_options.ActiveSongChordIds, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_skillsByPair.Count > 0)
        {
            var orderedPairs = _skillsByPair.Values
                .Where(s => !string.Equals(s.FromChordId, s.ToChordId, StringComparison.OrdinalIgnoreCase) &&
                            _chordsById.ContainsKey(s.FromChordId) && _chordsById.ContainsKey(s.ToChordId))
                .OrderByDescending(s =>
                {
                    var errorScore = (1.0 - s.SuccessRate) * 2000.0;
                    var slowScore = s.MedianTransitionTimeMs;
                    var songBoost = (activeSongSet.Contains(s.FromChordId) || activeSongSet.Contains(s.ToChordId)) ? 600.0 : 0.0;
                    return errorScore + slowScore + songBoost;
                })
                .Take(3)
                .ToList();

            if (orderedPairs.Count > 0)
            {
                _drillDirectedPairs = true;
                List<string> chain = orderedPairs.SelectMany(pair => new[] { pair.FromChordId, pair.ToChordId }).ToList();
                return chain;
            }
        }

        return ["Am", "C", "G", "D", "Em"];
    }

    private ChordTransitionSkill GetOrCreatePairSkill(string fromChordId, string toChordId)
    {
        var key = NormalizeKey(fromChordId, toChordId);
        if (_skillsByPair.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var created = new ChordTransitionSkill
        {
            Id = Guid.NewGuid(),
            UserId = _options.UserId,
            FromChordId = ResolveChord(fromChordId).Id,
            ToChordId = ResolveChord(toChordId).Id,
            CurrentWorkingBpm = CurrentBpm
        };
        _skillsByPair[key] = created;
        return created;
    }

    private Chord ResolveChord(string chordId) =>
        _chordsById.TryGetValue(chordId, out var chord)
            ? chord
            : throw new InvalidOperationException($"Chord '{chordId}' not found in available catalog.");

    private void ValidateChordExists(string chordId)
    {
        if (!_chordsById.ContainsKey(chordId))
        {
            throw new ArgumentException($"Unknown chord '{chordId}'.", nameof(chordId));
        }
    }

    private static (string From, string To) NormalizeKey(string from, string to) =>
        (from.ToUpperInvariant(), to.ToUpperInvariant());

    private static double ComputeMedian(List<double> values)
    {
        if (values.Count == 0)
        {
            return 0.0;
        }

        var sorted = values.OrderBy(v => v).ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1
            ? sorted[mid]
            : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}
