using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Core.Training;

public sealed record ChordOptionChoice(
    string ChordId,
    string Symbol,
    string RussianName,
    string DisplayLabel);

public sealed class ChordHint
{
    public ChordHintLevel Level { get; init; }
    public string Title { get; init; } = string.Empty;
    public string SummaryText { get; init; } = string.Empty;
    public IReadOnlyList<int> SoundingStrings { get; init; } = [];
    public IReadOnlyList<int> MutedStrings { get; init; } = [];
    public int? BassString { get; init; }
    public PitchClass? BassNote { get; init; }
    public IReadOnlyList<StringFretFinger> PartialPositions { get; init; } = [];
    public ChordShape? FullShape { get; init; }
    public IReadOnlyList<double> AudioPreviewFrequenciesHz { get; init; } = [];
}

public sealed class ChordTrainerQuestion
{
    public Guid QuestionId { get; init; } = Guid.NewGuid();
    public required Chord Chord { get; init; }
    public required ChordShape Shape { get; init; }
    public ChordTrainerMode RequestedMode { get; init; }
    public ChordTrainerMode EffectiveSubMode { get; init; }
    public string PromptText { get; init; } = string.Empty;
    public bool ShouldHideChordName { get; init; }
    public bool ShouldHideChordShape { get; init; }
    public IReadOnlyList<ChordOptionChoice> Choices { get; init; } = [];
}

public sealed class ChordAttemptResult
{
    public required PracticeAttempt Attempt { get; init; }
    public required ChordSkill UpdatedSkill { get; init; }
    public bool IsCorrect { get; init; }
    public string Explanation { get; init; } = string.Empty;
}

public sealed class ChordTrainerSessionOptions
{
    public Guid UserId { get; init; }
    public ChordTrainerMode Mode { get; init; } = ChordTrainerMode.NameToChord;
    public IReadOnlyList<Chord>? ChordPool { get; init; }
    public UserSettings? UserSettings { get; init; }
    public IReadOnlyCollection<string>? ExcludedChordIds { get; init; }
    public IReadOnlyCollection<string>? ActiveSongChordIds { get; init; }
    public int OptionCount { get; init; } = 4;
    public Tuning? Tuning { get; init; }
    public int CapoFret { get; init; }
    public int? RandomSeed { get; init; }
}

/// <summary>
/// Stateful engine for the Chord Memorization Trainer (Spec 3.3 - 3.5, Modes A-E, 5-level hints,
/// and independent per-metric ChordSkill updates).
/// </summary>
public sealed class ChordTrainerSessionEngine
{
    private readonly ChordTrainerSessionOptions _options;
    private readonly IReadOnlyList<Chord> _eligibleChords;
    private readonly Dictionary<string, ChordSkill> _skillsByChordId;
    private readonly HashSet<string> _activeSongChordIds;
    private readonly Tuning _tuning;
    private readonly Queue<Chord> _adaptiveQueue = new();
    private readonly Random _random;
    private readonly List<PracticeAttempt> _attempts = [];
    private int _sequentialCursor;

    public PracticeSession Session { get; }
    public ChordTrainerMode Mode => _options.Mode;
    private DateTimeOffset? _pausedAt;
    private TimeSpan _pausedDuration;
    public bool IsPaused => _pausedAt.HasValue;
    public bool IsCompleted { get; private set; }
    public ChordTrainerQuestion? CurrentQuestion { get; private set; }
    public ChordHintLevel CurrentHintLevel { get; private set; } = ChordHintLevel.None;
    public int HintsUsedForCurrent { get; private set; }
    public IReadOnlyList<PracticeAttempt> Attempts => _attempts;

    public ChordTrainerSessionEngine(
        ChordTrainerSessionOptions options,
        IEnumerable<ChordSkill>? existingSkills = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _tuning = options.Tuning ?? Tuning.Standard;
        _random = options.RandomSeed.HasValue ? new Random(options.RandomSeed.Value) : Random.Shared;

        _skillsByChordId = new Dictionary<string, ChordSkill>(StringComparer.OrdinalIgnoreCase);
        if (existingSkills is not null)
        {
            foreach (var skill in existingSkills)
            {
                _skillsByChordId[skill.ChordId] = skill;
            }
        }

        _activeSongChordIds = options.ActiveSongChordIds is not null
            ? new HashSet<string>(options.ActiveSongChordIds, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var excluded = options.ExcludedChordIds is not null
            ? new HashSet<string>(options.ExcludedChordIds, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var sourcePool = options.ChordPool is { Count: > 0 }
            ? options.ChordPool
            : DefaultChordCatalog.All;

        var filtered = sourcePool
            .Where(c => c.Shapes.Count > 0)
            .Where(c => !excluded.Contains(c.Id))
            .Where(c => !_skillsByChordId.TryGetValue(c.Id, out var sk) || !sk.IsExcluded)
            .ToList();

        if (filtered.Count == 0)
        {
            filtered = sourcePool.Where(c => c.Shapes.Count > 0).ToList();
        }

        if (filtered.Count == 0)
        {
            throw new InvalidOperationException("Chord pool must contain at least one chord with a playable shape.");
        }

        _eligibleChords = filtered;
        Session = new PracticeSession
        {
            Id = Guid.NewGuid(),
            UserId = options.UserId,
            ModuleType = PracticeModuleType.Chords,
            ModeName = options.Mode.ToString(),
            StartedAtUtc = DateTimeOffset.UtcNow
        };
    }

    public IReadOnlyDictionary<string, ChordSkill> Skills => _skillsByChordId;

    public void Pause()
    {
        _pausedAt ??= DateTimeOffset.UtcNow;
        UpdateDuration(_pausedAt.Value);
    }

    public void Resume()
    {
        if (_pausedAt.HasValue)
        {
            _pausedDuration += DateTimeOffset.UtcNow - _pausedAt.Value;
            _pausedAt = null;
        }
    }

    private void UpdateDuration(DateTimeOffset now)
    {
        Session.ActiveDurationSeconds = Math.Max(0, (int)((_pausedAt ?? now) - Session.StartedAtUtc - _pausedDuration).TotalSeconds);
    }

    public PracticeSession FinishSession(DateTimeOffset? endedAtUtc = null)
    {
        IsCompleted = true;
        Session.EndedAtUtc = endedAtUtc ?? DateTimeOffset.UtcNow;
        UpdateDuration(Session.EndedAtUtc.Value);
        return Session;
    }

    /// <summary>
    /// Selects the next chord and generates a mode-appropriate question.
    /// </summary>
    public ChordTrainerQuestion NextQuestion(DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var chord = SelectNextChord(now);
        var shape = chord.PrimaryShape!;
        var effectiveSubMode = ResolveEffectiveSubMode(chord);

        CurrentHintLevel = ChordHintLevel.None;
        HintsUsedForCurrent = 0;

        CurrentQuestion = BuildQuestion(chord, shape, _options.Mode, effectiveSubMode);
        return CurrentQuestion;
    }

    /// <summary>
    /// Generates a question for an explicitly chosen chord (e.g., practicing a specific card from catalog).
    /// </summary>
    public ChordTrainerQuestion PresentChord(Chord chord, ChordShape? shape = null, ChordTrainerMode? overrideMode = null)
    {
        ArgumentNullException.ThrowIfNull(chord);
        var selectedShape = shape ?? chord.PrimaryShape
            ?? throw new InvalidOperationException($"Chord '{chord.Symbol}' has no shapes.");

        var requestedMode = overrideMode ?? _options.Mode;
        var effectiveSubMode = requestedMode == ChordTrainerMode.AdaptiveRandom
            ? PickWeakestSubMode(GetOrCreateSkill(chord.Id))
            : requestedMode;

        CurrentHintLevel = ChordHintLevel.None;
        HintsUsedForCurrent = 0;

        CurrentQuestion = BuildQuestion(chord, selectedShape, requestedMode, effectiveSubMode);
        return CurrentQuestion;
    }

    /// <summary>
    /// Resets hint progress on the current chord so the user can try recalling it again.
    /// </summary>
    public ChordTrainerQuestion RepeatCurrent()
    {
        if (CurrentQuestion is null)
        {
            return NextQuestion();
        }

        CurrentHintLevel = ChordHintLevel.None;
        HintsUsedForCurrent = 0;
        CurrentQuestion = BuildQuestion(
            CurrentQuestion.Chord,
            CurrentQuestion.Shape,
            CurrentQuestion.RequestedMode,
            CurrentQuestion.EffectiveSubMode);
        return CurrentQuestion;
    }

    /// <summary>
    /// Reveals the next hint level (1 -> 2 -> 3 -> 4 -> 5) and records the depth used.
    /// </summary>
    public ChordHint RevealNextHint()
    {
        if (CurrentQuestion is null)
        {
            throw new InvalidOperationException("No active chord question.");
        }

        var nextLevelInt = Math.Min((int)ChordHintLevel.AudioPreview, (int)CurrentHintLevel + 1);
        CurrentHintLevel = (ChordHintLevel)nextLevelInt;
        HintsUsedForCurrent = Math.Max(HintsUsedForCurrent, nextLevelInt);

        return GetHint(CurrentHintLevel);
    }

    /// <summary>
    /// Builds the structured hint payload for any requested level 1..5.
    /// </summary>
    public ChordHint GetHint(ChordHintLevel level)
    {
        if (CurrentQuestion is null)
        {
            throw new InvalidOperationException("No active chord question.");
        }

        var chord = CurrentQuestion.Chord;
        var shape = CurrentQuestion.Shape;
        var bassString = shape.BassString;
        var bassNote = bassString.HasValue
            ? shape.Positions.FirstOrDefault(p => p.StringNumber == bassString.Value) is { IsSounding: true } bassPos
                ? _tuning.GetPitchClass(bassPos.StringNumber, bassPos.Fret, _options.CapoFret)
                : (PitchClass?)null
            : null;

        return level switch
        {
            ChordHintLevel.NameTypeAndNotes => new ChordHint
            {
                Level = level,
                Title = "Подсказка 1: Тип и состав нот",
                SummaryText = $"{chord.Symbol} ({chord.RussianName}) — ноты: {chord.FormatNotes()} ({chord.FormatFormula()})"
            },
            ChordHintLevel.SoundingMutedAndBass => new ChordHint
            {
                Level = level,
                Title = "Подсказка 2: Струны и бас",
                SummaryText = BuildStringsSummary(shape, bassString, bassNote),
                SoundingStrings = shape.SoundingStrings,
                MutedStrings = shape.MutedStrings,
                BassString = bassString,
                BassNote = bassNote
            },
            ChordHintLevel.PartialShape => new ChordHint
            {
                Level = level,
                Title = "Подсказка 3: Тоника и опорный палец",
                SummaryText = "Показаны тоника аккорда и базовый опорный палец.",
                SoundingStrings = shape.SoundingStrings,
                MutedStrings = shape.MutedStrings,
                BassString = bassString,
                BassNote = bassNote,
                PartialPositions = SelectPartialHintPositions(shape)
            },
            ChordHintLevel.FullShape => new ChordHint
            {
                Level = level,
                Title = "Подсказка 4: Полная аппликатура",
                SummaryText = $"Полная схема: {shape.Name}",
                SoundingStrings = shape.SoundingStrings,
                MutedStrings = shape.MutedStrings,
                BassString = bassString,
                BassNote = bassNote,
                PartialPositions = SelectPartialHintPositions(shape),
                FullShape = shape
            },
            ChordHintLevel.AudioPreview => new ChordHint
            {
                Level = level,
                Title = "Подсказка 5: Аудиопример звучания",
                SummaryText = "Прослушайте эталонное звучание аккорда.",
                SoundingStrings = shape.SoundingStrings,
                MutedStrings = shape.MutedStrings,
                BassString = bassString,
                BassNote = bassNote,
                PartialPositions = SelectPartialHintPositions(shape),
                FullShape = shape,
                AudioPreviewFrequenciesHz = shape.GetFrequenciesHz(_tuning, _options.CapoFret)
            },
            _ => new ChordHint { Level = ChordHintLevel.None }
        };
    }

    public ChordAttemptResult SkipCurrent(int responseTimeMs = 0, DateTimeOffset? nowUtc = null)
    {
        if (CurrentQuestion is null)
        {
            throw new InvalidOperationException("No active chord question.");
        }

        return SubmitAnswer(
            userAnswerOrChordId: null,
            verificationMethod: VerificationMethod.InteractiveUi,
            responseTimeMs: responseTimeMs,
            forcedOutcome: AttemptOutcome.Skipped,
            nowUtc: nowUtc);
    }

    /// <summary>
    /// Evaluates the learner's response, records an idempotent <see cref="PracticeAttempt"/>,
    /// and updates only the relevant <see cref="ChordSkill"/> dimension(s).
    /// </summary>
    public ChordAttemptResult SubmitAnswer(
        string? userAnswerOrChordId,
        VerificationMethod verificationMethod = VerificationMethod.InteractiveUi,
        int responseTimeMs = 1500,
        double? audioConfidence = null,
        AttemptOutcome? forcedOutcome = null,
        DateTimeOffset? nowUtc = null)
    {
        if (CurrentQuestion is null)
        {
            throw new InvalidOperationException("No active chord question.");
        }

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var question = CurrentQuestion;
        var chord = question.Chord;
        var skill = GetOrCreateSkill(chord.Id);

        var outcome = forcedOutcome ?? EvaluateTextOrChoiceOutcome(question, userAnswerOrChordId);
        var isCorrect = outcome == AttemptOutcome.Correct;

        if (outcome is AttemptOutcome.Correct or AttemptOutcome.Incorrect)
        {
            ApplyIndependentSkillUpdates(
                skill,
                question.EffectiveSubMode,
                isCorrect,
                HintsUsedForCurrent,
                verificationMethod,
                responseTimeMs,
                now);
        }

        if (outcome != AttemptOutcome.Skipped)
        {
            UpdateDuration(now);
            Session.TotalAttempts++;
            if (isCorrect)
            {
                Session.SuccessfulAttempts++;
            }
        }

        var attempt = new PracticeAttempt
        {
            Id = Guid.NewGuid(),
            UserId = _options.UserId,
            PracticeSessionId = Session.Id,
            ModuleType = PracticeModuleType.Chords,
            SubMode = question.EffectiveSubMode.ToString(),
            TargetChordId = chord.Id,
            Outcome = outcome,
            VerificationMethod = verificationMethod,
            HintsUsed = HintsUsedForCurrent,
            ResponseTimeMs = Math.Max(0, responseTimeMs),
            AudioConfidence = audioConfidence,
            CreatedAtUtc = now
        };

        _attempts.Add(attempt);

        return new ChordAttemptResult
        {
            Attempt = attempt,
            UpdatedSkill = skill,
            IsCorrect = isCorrect,
            Explanation = BuildOutcomeExplanation(chord, outcome)
        };
    }

    private Chord SelectNextChord(DateTimeOffset now)
    {
        if (_options.Mode != ChordTrainerMode.AdaptiveRandom)
        {
            var chord = _eligibleChords[_sequentialCursor % _eligibleChords.Count];
            _sequentialCursor++;
            return chord;
        }

        if (_adaptiveQueue.Count == 0)
        {
            AdaptiveSelectionResult selection = new AdaptiveMaterialSelector().SelectChords(new AdaptiveSelectionRequest
            {
                CatalogChords = _eligibleChords,
                ChordSkills = _skillsByChordId.Values.ToList(),
                ActiveSongChordIds = _activeSongChordIds,
                UserSettings = _options.UserSettings,
                NowUtc = now
            });
            foreach (AdaptiveSelectedChord item in selection.Items)
            {
                _adaptiveQueue.Enqueue(item.Chord);
            }

            if (_adaptiveQueue.Count > 1 && _adaptiveQueue.Peek().Id == CurrentQuestion?.Chord.Id)
            {
                _adaptiveQueue.Enqueue(_adaptiveQueue.Dequeue());
            }
        }

        return _adaptiveQueue.Count > 0 ? _adaptiveQueue.Dequeue() : _eligibleChords[_sequentialCursor++ % _eligibleChords.Count];
    }

    private ChordTrainerMode ResolveEffectiveSubMode(Chord chord)
    {
        if (_options.Mode != ChordTrainerMode.AdaptiveRandom)
        {
            return _options.Mode;
        }

        return PickWeakestSubMode(GetOrCreateSkill(chord.Id));
    }

    private static ChordTrainerMode PickWeakestSubMode(ChordSkill skill)
    {
        var candidates = new (ChordTrainerMode Mode, double Score)[]
        {
            (ChordTrainerMode.NameToChord, skill.ShapeRecall),
            (ChordTrainerMode.ShapeToName, skill.ShapeRecognition),
            (ChordTrainerMode.RussianToSymbol, skill.SymbolKnowledge),
            (ChordTrainerMode.SymbolToRussian, skill.RussianNameKnowledge)
        };

        return candidates.OrderBy(c => c.Score).First().Mode;
    }

    private ChordTrainerQuestion BuildQuestion(
        Chord chord,
        ChordShape shape,
        ChordTrainerMode requestedMode,
        ChordTrainerMode effectiveSubMode)
    {
        var choices = effectiveSubMode is ChordTrainerMode.ShapeToName
            or ChordTrainerMode.RussianToSymbol
            or ChordTrainerMode.SymbolToRussian
            ? BuildChoices(chord, effectiveSubMode)
            : Array.Empty<ChordOptionChoice>();

        var promptText = effectiveSubMode switch
        {
            ChordTrainerMode.NameToChord => $"Вспомните и сыграйте аккорд: {chord.Symbol} ({chord.RussianName})",
            ChordTrainerMode.ShapeToName => "Определите аккорд по аппликатуре",
            ChordTrainerMode.RussianToSymbol => $"Выберите буквенное обозначение для: {chord.RussianName}",
            ChordTrainerMode.SymbolToRussian => $"Выберите русское название для: {chord.Symbol}",
            _ => chord.Symbol
        };

        return new ChordTrainerQuestion
        {
            Chord = chord,
            Shape = shape,
            RequestedMode = requestedMode,
            EffectiveSubMode = effectiveSubMode,
            PromptText = promptText,
            ShouldHideChordName = effectiveSubMode == ChordTrainerMode.ShapeToName,
            ShouldHideChordShape = effectiveSubMode != ChordTrainerMode.ShapeToName,
            Choices = choices
        };
    }

    private IReadOnlyList<ChordOptionChoice> BuildChoices(Chord target, ChordTrainerMode subMode)
    {
        var count = Math.Clamp(_options.OptionCount, 2, Math.Max(2, _eligibleChords.Count));
        var pool = _eligibleChords.Count >= count ? _eligibleChords : DefaultChordCatalog.All;

        var distractors = pool
            .Where(c => !string.Equals(c.Id, target.Id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.RootNote == target.RootNote ? 0 : 1) // Prefer plausible same-root distractors
            .ThenBy(_ => _random.Next())
            .Take(count - 1)
            .ToList();

        var all = new List<Chord> { target };
        all.AddRange(distractors);

        return all
            .OrderBy(_ => _random.Next())
            .Select(c => new ChordOptionChoice(
                c.Id,
                c.Symbol,
                c.RussianName,
                subMode switch
                {
                    ChordTrainerMode.RussianToSymbol => c.Symbol,
                    ChordTrainerMode.SymbolToRussian => c.RussianName,
                    _ => $"{c.Symbol} — {c.RussianName}"
                }))
            .ToList();
    }

    private static AttemptOutcome EvaluateTextOrChoiceOutcome(
        ChordTrainerQuestion question,
        string? userAnswerOrChordId)
    {
        if (string.IsNullOrWhiteSpace(userAnswerOrChordId))
        {
            return AttemptOutcome.Incorrect;
        }

        var trimmed = userAnswerOrChordId.Trim();
        var chord = question.Chord;

        var matches = question.EffectiveSubMode switch
        {
            ChordTrainerMode.RussianToSymbol =>
                string.Equals(DefaultChordCatalog.NormalizeSymbol(trimmed), chord.Symbol, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, chord.Id, StringComparison.OrdinalIgnoreCase),
            ChordTrainerMode.SymbolToRussian =>
                string.Equals(trimmed, chord.RussianName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, chord.Id, StringComparison.OrdinalIgnoreCase),
            _ =>
                string.Equals(trimmed, chord.Id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(DefaultChordCatalog.NormalizeSymbol(trimmed), chord.Symbol, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, chord.RussianName, StringComparison.OrdinalIgnoreCase)
        };

        return matches ? AttemptOutcome.Correct : AttemptOutcome.Incorrect;
    }

    private static void ApplyIndependentSkillUpdates(
        ChordSkill skill,
        ChordTrainerMode subMode,
        bool isCorrect,
        int hintsUsed,
        VerificationMethod verificationMethod,
        int responseTimeMs,
        DateTimeOffset now)
    {
        var previousTotal = skill.TotalAttempts;
        skill.TotalAttempts++;
        skill.LastPracticedAtUtc = now;

        if (responseTimeMs > 0)
        {
            skill.AverageResponseTimeMs = previousTotal == 0
                ? responseTimeMs
                : ((skill.AverageResponseTimeMs * previousTotal) + responseTimeMs) / skill.TotalAttempts;
        }

        if (isCorrect)
        {
            skill.CorrectAttempts++;
            skill.ConsecutiveSuccesses++;
        }
        else
        {
            skill.ConsecutiveSuccesses = 0;
        }

        // Hint penalty factor: 0 hints = full boost, >=4 hints (full shape / audio shown) penalizes recall
        var hintMultiplier = hintsUsed switch
        {
            <= 0 => 1.0,
            1 => 0.75,
            2 => 0.45,
            3 => 0.20,
            _ => -0.25
        };

        var recallDelta = isCorrect
            ? 0.25 * hintMultiplier
            : -0.15;

        switch (subMode)
        {
            case ChordTrainerMode.NameToChord:
                skill.ShapeRecall = Clamp01(skill.ShapeRecall + recallDelta);
                if (verificationMethod == VerificationMethod.AudioVerified)
                {
                    var audioDelta = isCorrect ? 0.25 : -0.15;
                    skill.AudioExecution = Clamp01(skill.AudioExecution + audioDelta);
                }
                break;

            case ChordTrainerMode.ShapeToName:
                skill.ShapeRecognition = Clamp01(skill.ShapeRecognition + recallDelta);
                if (isCorrect && hintsUsed == 0)
                {
                    skill.SymbolKnowledge = Clamp01(skill.SymbolKnowledge + 0.08);
                }
                else if (!isCorrect)
                {
                    skill.SymbolKnowledge = Clamp01(skill.SymbolKnowledge - 0.05);
                }
                break;

            case ChordTrainerMode.RussianToSymbol:
                skill.SymbolKnowledge = Clamp01(skill.SymbolKnowledge + recallDelta);
                break;

            case ChordTrainerMode.SymbolToRussian:
                skill.RussianNameKnowledge = Clamp01(skill.RussianNameKnowledge + recallDelta);
                break;
        }

        new SpacedRepetitionScheduler().UpdateChordSkill(skill, isCorrect ? AttemptOutcome.Correct : AttemptOutcome.Incorrect, responseTimeMs, hintsUsed, now);
        skill.TrackMastery(now);
    }

    private ChordSkill GetOrCreateSkill(string chordId)
    {
        if (_skillsByChordId.TryGetValue(chordId, out var existing))
        {
            return existing;
        }

        var created = new ChordSkill
        {
            Id = Guid.NewGuid(),
            UserId = _options.UserId,
            ChordId = chordId
        };
        _skillsByChordId[chordId] = created;
        return created;
    }

    private static IReadOnlyList<StringFretFinger> SelectPartialHintPositions(ChordShape shape)
    {
        var roots = shape.Positions.Where(p => p.IsRoot && p.IsSounding).ToList();
        var anchor = shape.Positions
            .Where(p => p.IsFretted && p.Finger == FingerNumber.Index)
            .Take(1);

        return roots.Concat(anchor).Distinct().ToList();
    }

    private string BuildStringsSummary(ChordShape shape, int? bassString, PitchClass? bassNote)
    {
        var sounding = shape.SoundingStrings.Count > 0
            ? string.Join(", ", shape.SoundingStrings)
            : "нет";
        var muted = shape.MutedStrings.Count > 0
            ? string.Join(", ", shape.MutedStrings)
            : "нет";
        var bassText = bassString.HasValue && bassNote.HasValue
            ? $"{bassString.Value}-я ({NoteNameHelper.ToSymbol(bassNote.Value)})"
            : "—";

        return $"Звучат струны: {sounding}; глушить (X): {muted}; басовая: {bassText}";
    }

    private static string BuildOutcomeExplanation(Chord chord, AttemptOutcome outcome) => outcome switch
    {
        AttemptOutcome.Correct => $"Верно: {chord.Symbol} ({chord.RussianName}).",
        AttemptOutcome.LowConfidence => "Низкая уверенность микрофона — попытка не штрафует память.",
        AttemptOutcome.NoSignal => "Сигнал не обнаружен — попробуйте сыграть громче или подтвердить вручную.",
        AttemptOutcome.Skipped => $"Задание пропущено ({chord.Symbol}).",
        _ => $"Правильный ответ: {chord.Symbol} — {chord.RussianName}."
    };

    private static double Clamp01(double value) => Math.Clamp(value, 0.0, 1.0);
}
