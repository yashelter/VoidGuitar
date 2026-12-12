using System.Text.Json;
using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Core.Training;

public enum RhythmDurationKind
{
    Whole = 0,
    DottedHalf = 1,
    Half = 2,
    DottedQuarter = 3,
    Quarter = 4,
    DottedEighth = 5,
    Eighth = 6,
    Sixteenth = 7,
    WholeRest = 8,
    HalfRest = 9,
    QuarterRest = 10,
    EighthRest = 11,
    SixteenthRest = 12
}

public sealed record RhythmTokenDescriptor(
    RhythmDurationKind Kind,
    string RussianName,
    string Code,
    int SixteenthUnits,
    double BeatsInFourFour,
    bool IsRest);

public sealed record MelodyNotePrompt(
    int Index,
    int WrittenMidiNote,
    int SoundingMidiNote,
    PitchClass PitchClass,
    int StaffStepsFromE4,
    string Accidental,
    RhythmDurationKind Duration,
    int SuggestedString,
    int SuggestedFret);

public sealed record FretboardPositionTarget(
    int StringNumber,
    int Fret,
    int MidiNote,
    PitchClass PitchClass);

public sealed record TopicProgressionItem(
    TheoryTopic Topic,
    TheoryTopicStatus Status,
    double MasteryScore,
    bool IsAccessible);

public sealed class TheoryQuestion
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string TopicId { get; init; } = string.Empty;
    public TheoryExerciseType ExerciseType { get; init; }
    public TheoryDifficultyTier DifficultyTier { get; init; } = TheoryDifficultyTier.Tier1_Basics;
    public string PromptText { get; init; } = string.Empty;
    public string CoverageItemKey { get; init; } = string.Empty;
    public string ExplanationText { get; init; } = string.Empty;

    // Fretboard exercises (1, 2) & PlaySingleNote (9)
    public PitchClass? TargetPitchClass { get; init; }
    public string? TargetNoteSymbol { get; init; }
    public string? TargetRussianName { get; init; }
    public int? RestrictedStringNumber { get; init; }
    public int MaxFret { get; init; } = 12;
    public int? HighlightedStringNumber { get; init; }
    public int? HighlightedFret { get; init; }
    public int? TargetMidiNote { get; init; }
    public double? TargetFrequencyHz { get; init; }
    public double CentsTolerance { get; init; } = 35.0;
    public IReadOnlyList<double> TargetFrequenciesHz { get; init; } = [];
    public IReadOnlyList<FretboardPositionTarget> TargetFretboardPositions { get; init; } = [];

    // Staff reading (3)
    public int? WrittenMidiNote { get; init; }
    public int? StaffStepsFromE4 { get; init; }
    public string? Accidental { get; init; }

    // Translation (4)
    public bool ExpectRussianAnswer { get; init; }
    public bool PreferFlats { get; init; }

    // Duration & Rhythm Bar (5, 6)
    public RhythmDurationKind? TargetDuration { get; init; }
    public string? TimeSignature { get; init; }
    public int RequiredSixteenthUnits { get; init; }
    public IReadOnlyList<RhythmTokenDescriptor> AvailableRhythmTokens { get; init; } = [];

    // Rhythm Tap (7)
    public int TargetBpm { get; init; } = 80;
    public IReadOnlyList<RhythmDurationKind> TargetRhythmPattern { get; init; } = [];
    public IReadOnlyList<double> ExpectedTapTimesMs { get; init; } = [];
    public double TapToleranceMs { get; init; } = 90.0;

    // Short Melody (8)
    public IReadOnlyList<MelodyNotePrompt> MelodyNotes { get; init; } = [];

    // Stage 9: Intervals & Chord Formulas
    public string? FormulaText { get; init; }
    public string? TargetChordOrIntervalName { get; init; }
    public IReadOnlyList<int> TargetMidiNotes { get; init; } = [];
    public IReadOnlyList<string> AvailableNoteTokens { get; init; } = [];
    public IReadOnlyList<string> ExpectedNoteTokens { get; init; } = [];

    public IReadOnlyList<string> Choices { get; init; } = [];
}

public sealed class TheoryAnswer
{
    public int? StringNumber { get; init; }
    public int? Fret { get; init; }
    public string? TextAnswer { get; init; }
    public RhythmDurationKind? SelectedDuration { get; init; }
    public IReadOnlyList<RhythmDurationKind>? RhythmBarSequence { get; init; }
    public IReadOnlyList<double>? TapTimestampsMs { get; init; }
    public IReadOnlyList<string>? MelodyNoteAnswers { get; init; }
    public IReadOnlyList<string>? SelectedNoteTokens { get; init; }
    public double? DetectedFrequencyHz { get; init; }
    public double? AudioConfidence { get; init; }
    public bool? ManualConfirmation { get; init; }

    public static TheoryAnswer FretboardPosition(int stringNumber, int fret) =>
        new() { StringNumber = stringNumber, Fret = fret };

    public static TheoryAnswer NoteName(string textAnswer) =>
        new() { TextAnswer = textAnswer };

    public static TheoryAnswer Duration(RhythmDurationKind duration) =>
        new() { SelectedDuration = duration };

    public static TheoryAnswer RhythmSequence(IReadOnlyList<RhythmDurationKind> sequence) =>
        new() { RhythmBarSequence = sequence };

    public static TheoryAnswer RhythmTaps(IReadOnlyList<double> tapTimestampsMs) =>
        new() { TapTimestampsMs = tapTimestampsMs };

    public static TheoryAnswer MelodyNotes(IReadOnlyList<string> noteAnswers) =>
        new() { MelodyNoteAnswers = noteAnswers };

    public static TheoryAnswer NoteTokens(IReadOnlyList<string> tokens) =>
        new() { SelectedNoteTokens = tokens };

    public static TheoryAnswer PlayedAudio(double detectedFrequencyHz, double confidence = 1.0) =>
        new() { DetectedFrequencyHz = detectedFrequencyHz, AudioConfidence = confidence };

    public static TheoryAnswer ManualPlayConfirmation(bool confirmed) =>
        new() { ManualConfirmation = confirmed };
}

public sealed class RhythmTapEvaluation
{
    public bool IsCorrect { get; init; }
    public double AccuracyScore { get; init; }
    public double MeanAbsErrorMs { get; init; }
    public double MaxAbsErrorMs { get; init; }
    public IReadOnlyList<double> PerTapOffsetsMs { get; init; } = [];
    public int ExpectedTapCount { get; init; }
    public int ActualTapCount { get; init; }
}

public sealed class TheoryValidationResult
{
    public AttemptOutcome Outcome { get; init; }
    public bool IsCorrect => Outcome == AttemptOutcome.Correct;
    public double Score { get; init; }
    public string Feedback { get; init; } = string.Empty;
    public string ExplanationText { get; init; } = string.Empty;
    public IReadOnlyList<double> CorrectionFrequenciesHz { get; init; } = [];
    public IReadOnlyList<FretboardPositionTarget> CorrectionFretboardPositions { get; init; } = [];
    public RhythmTapEvaluation? RhythmTapEvaluation { get; init; }
}

/// <summary>
/// Question generator, validator, micro-lesson provider, and open topic progression manager for all theory exercise types (Spec 4.3).
/// </summary>
public sealed class TheoryTrainerEngine
{
    private static readonly IReadOnlyDictionary<RhythmDurationKind, RhythmTokenDescriptor> DurationCatalog =
        new Dictionary<RhythmDurationKind, RhythmTokenDescriptor>
        {
            [RhythmDurationKind.Whole] = new(RhythmDurationKind.Whole, "Целая нота", "1/1", 16, 4.0, false),
            [RhythmDurationKind.DottedHalf] = new(RhythmDurationKind.DottedHalf, "Половинная нота с точкой", "3/4", 12, 3.0, false),
            [RhythmDurationKind.Half] = new(RhythmDurationKind.Half, "Половинная нота", "1/2", 8, 2.0, false),
            [RhythmDurationKind.DottedQuarter] = new(RhythmDurationKind.DottedQuarter, "Четвертная нота с точкой", "3/8", 6, 1.5, false),
            [RhythmDurationKind.Quarter] = new(RhythmDurationKind.Quarter, "Четвертная нота", "1/4", 4, 1.0, false),
            [RhythmDurationKind.DottedEighth] = new(RhythmDurationKind.DottedEighth, "Восьмая нота с точкой", "3/16", 3, 0.75, false),
            [RhythmDurationKind.Eighth] = new(RhythmDurationKind.Eighth, "Восьмая нота", "1/8", 2, 0.5, false),
            [RhythmDurationKind.Sixteenth] = new(RhythmDurationKind.Sixteenth, "Шестнадцатая нота", "1/16", 1, 0.25, false),
            [RhythmDurationKind.WholeRest] = new(RhythmDurationKind.WholeRest, "Целая пауза", "1/1r", 16, 4.0, true),
            [RhythmDurationKind.HalfRest] = new(RhythmDurationKind.HalfRest, "Половинная пауза", "1/2r", 8, 2.0, true),
            [RhythmDurationKind.QuarterRest] = new(RhythmDurationKind.QuarterRest, "Четвертная пауза", "1/4r", 4, 1.0, true),
            [RhythmDurationKind.EighthRest] = new(RhythmDurationKind.EighthRest, "Восьмая пауза", "1/8r", 2, 0.5, true),
            [RhythmDurationKind.SixteenthRest] = new(RhythmDurationKind.SixteenthRest, "Шестнадцатая пауза", "1/16r", 1, 0.25, true)
        };

    private static readonly int[] NaturalSemitones = [0, 2, 4, 5, 7, 9, 11];
    private static readonly PitchClass[] NaturalPitchClasses =
    [
        PitchClass.C, PitchClass.D, PitchClass.E, PitchClass.F, PitchClass.G, PitchClass.A, PitchClass.B
    ];

    private static readonly IReadOnlyDictionary<string, int> RequiredCoverageByTopic =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["theory-stage-1"] = 7,
            ["theory-stage-2"] = 6,
            ["theory-stage-3"] = 6,
            ["theory-stage-4"] = 6,
            ["theory-stage-5"] = 6,
            ["theory-stage-6"] = 4,
            ["theory-stage-7"] = 3,
            ["theory-stage-8"] = 4,
            ["theory-stage-9"] = 5
        };

    private readonly Tuning _tuning;
    private readonly Random _random;
    private readonly Dictionary<(Guid UserId, string TopicId), HashSet<string>> _coveredItems = [];

    public TheoryTrainerEngine(Tuning? tuning = null, int? randomSeed = null)
    {
        _tuning = tuning ?? Tuning.Standard;
        _random = randomSeed.HasValue ? new Random(randomSeed.Value) : Random.Shared;
    }

    public static IReadOnlyList<RhythmTokenDescriptor> AllRhythmTokens => DurationCatalog.Values.ToList();

    public static RhythmTokenDescriptor GetDurationDescriptor(RhythmDurationKind kind) => DurationCatalog[kind];

    /// <summary>
    /// Returns the structured micro-lesson for a curriculum stage.
    /// </summary>
    public TheoryMicroLesson GetMicroLesson(string topicId) =>
        DefaultTheoryCatalog.GetMicroLesson(topicId)
            ?? throw new ArgumentException($"Unknown theory topic '{topicId}'.", nameof(topicId));

    /// <summary>
    /// Returns all 9 structured micro-lessons.
    /// </summary>
    public IReadOnlyList<TheoryMicroLesson> GetAllMicroLessons() =>
        DefaultTheoryCatalog.GetAllMicroLessons();

    /// <summary>
    /// Returns the set of distinct item keys answered correctly by the user for a given topic.
    /// </summary>
    public IReadOnlySet<string> GetCoveredItemKeys(Guid userId, string topicId) =>
        _coveredItems.TryGetValue((userId, topicId), out var set)
            ? set
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the minimum distinct item coverage required before a stage can be marked Completed.
    /// </summary>
    public int GetRequiredCoverageCount(string topicId) =>
        RequiredCoverageByTopic.TryGetValue(topicId, out var count) ? count : 4;

    /// <summary>
    /// Clears tracked item coverage for a user and topic.
    /// </summary>
    public void ResetTopicCoverage(Guid userId, string topicId)
    {
        _coveredItems.Remove((userId, topicId));
    }

    /// <summary>
    /// Returns all 9 curriculum stages with current progress. All stages are directly accessible without lockouts.
    /// </summary>
    public IReadOnlyList<TopicProgressionItem> GetTopicProgression(IEnumerable<TheorySkill> existingSkills)
    {
        var byTopic = existingSkills.ToDictionary(s => s.TheoryTopicId, StringComparer.OrdinalIgnoreCase);

        return DefaultTheoryCatalog.All
            .OrderBy(t => t.StageOrder)
            .Select(topic =>
            {
                byTopic.TryGetValue(topic.Id, out var skill);
                return new TopicProgressionItem(
                    topic,
                    skill?.Status ?? TheoryTopicStatus.NotStarted,
                    skill?.MasteryScore ?? 0.0,
                    IsAccessible: true);
            })
            .ToList();
    }

    /// <summary>
    /// Marks a familiar theory topic as skipped so the learner can jump directly to advanced topics.
    /// </summary>
    public void MarkTopicSkipped(TheorySkill skill, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(skill);
        skill.Status = TheoryTopicStatus.Skipped;
        skill.LastPracticedAtUtc = nowUtc ?? DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Generates an interactive question for a specific topic stage and difficulty tier.
    /// </summary>
    public TheoryQuestion GenerateQuestionForTopic(
        string topicId,
        TheoryExerciseType? preferredType = null,
        TheoryDifficultyTier tier = TheoryDifficultyTier.Tier1_Basics)
    {
        var topic = DefaultTheoryCatalog.FindById(topicId)
            ?? throw new ArgumentException($"Unknown theory topic '{topicId}'.", nameof(topicId));

        var type = preferredType ?? topic.SupportedExerciseTypes[_random.Next(topic.SupportedExerciseTypes.Count)];
        var maxFret = topic.Id switch
        {
            "theory-stage-2" => 0,
            "theory-stage-3" => tier switch
            {
                TheoryDifficultyTier.Tier1_Basics => 5,
                TheoryDifficultyTier.Tier2_Practice => 7,
                _ => 12
            },
            "theory-stage-4" => tier == TheoryDifficultyTier.Tier1_Basics ? 5 : 12,
            _ => 12
        };

        int? restrictedString = topic.Id == "theory-stage-3" ? (_random.Next(2) == 0 ? 6 : 5) : null;

        return GenerateQuestion(
            type,
            topicId: topic.Id,
            maxFret: maxFret,
            restrictedStringNumber: restrictedString,
            tier: tier);
    }

    /// <summary>
    /// Generates an interactive question of any of the supported exercise types.
    /// </summary>
    public TheoryQuestion GenerateQuestion(
        TheoryExerciseType exerciseType,
        string topicId = "theory-stage-1",
        int maxFret = 12,
        int? restrictedStringNumber = null,
        string? timeSignature = null,
        int targetBpm = 80,
        TheoryDifficultyTier tier = TheoryDifficultyTier.Tier1_Basics)
    {
        return exerciseType switch
        {
            TheoryExerciseType.FindNoteOnFretboard => CreateFindNoteOnFretboard(topicId, maxFret, restrictedStringNumber, tier),
            TheoryExerciseType.IdentifyFretboardPosition => CreateIdentifyFretboardPosition(topicId, maxFret, restrictedStringNumber, tier),
            TheoryExerciseType.ReadNoteOnStaff => CreateReadNoteOnStaff(topicId, tier),
            TheoryExerciseType.TranslateRussianSymbol => CreateTranslateRussianSymbol(topicId, tier),
            TheoryExerciseType.IdentifyDuration => CreateIdentifyDuration(topicId, tier),
            TheoryExerciseType.BuildRhythmBar => CreateBuildRhythmBar(topicId, timeSignature, tier),
            TheoryExerciseType.EvaluateRhythmTap => CreateEvaluateRhythmTap(topicId, timeSignature ?? "4/4", targetBpm, tier),
            TheoryExerciseType.ReadShortMelody => CreateReadShortMelody(topicId, tier),
            TheoryExerciseType.PlaySingleNote => CreatePlaySingleNote(topicId, maxFret, restrictedStringNumber, tier),
            TheoryExerciseType.IdentifyIntervalOrChordFormula => CreateIdentifyIntervalOrChordFormula(topicId, tier),
            TheoryExerciseType.BuildChordFormula => CreateBuildChordFormula(topicId, tier),
            _ => throw new ArgumentOutOfRangeException(nameof(exerciseType))
        };
    }

    /// <summary>
    /// Validates any user submission against the generated <see cref="TheoryQuestion"/>.
    /// </summary>
    public TheoryValidationResult ValidateAnswer(TheoryQuestion question, TheoryAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(answer);

        var result = question.ExerciseType switch
        {
            TheoryExerciseType.FindNoteOnFretboard => ValidateFindNoteOnFretboard(question, answer),
            TheoryExerciseType.IdentifyFretboardPosition => ValidateNoteNameAnswer(question, answer, enforceDirection: false),
            TheoryExerciseType.ReadNoteOnStaff => ValidateNoteNameAnswer(question, answer, enforceDirection: false),
            TheoryExerciseType.TranslateRussianSymbol => ValidateNoteNameAnswer(question, answer, enforceDirection: true),
            TheoryExerciseType.IdentifyDuration => ValidateDuration(question, answer),
            TheoryExerciseType.BuildRhythmBar => ValidateRhythmBar(question, answer),
            TheoryExerciseType.EvaluateRhythmTap => ValidateRhythmTap(question, answer),
            TheoryExerciseType.ReadShortMelody => ValidateShortMelody(question, answer),
            TheoryExerciseType.PlaySingleNote => ValidatePlaySingleNote(question, answer),
            TheoryExerciseType.IdentifyIntervalOrChordFormula => ValidateIntervalOrChordFormula(question, answer),
            TheoryExerciseType.BuildChordFormula => ValidateBuildChordFormula(question, answer),
            _ => throw new ArgumentOutOfRangeException(nameof(question.ExerciseType))
        };

        return AttachCorrectionContext(question, result);
    }

    /// <summary>
    /// Updates <see cref="TheorySkill"/> metrics and produces a <see cref="PracticeAttempt"/> isolated from chord skills.
    /// Stage completion requires &gt;= 6 attempts, &gt;= 0.80 accuracy &amp; mastery, and minimum distinct item coverage.
    /// </summary>
    public PracticeAttempt RecordAttempt(
        Guid userId,
        TheorySkill skill,
        TheoryQuestion question,
        TheoryValidationResult validation,
        VerificationMethod verificationMethod = VerificationMethod.InteractiveUi,
        int responseTimeMs = 1500,
        Guid? sessionId = null,
        DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(validation);

        var now = nowUtc ?? DateTimeOffset.UtcNow;

        PracticeAttempt attempt = new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            PracticeSessionId = sessionId,
            ModuleType = PracticeModuleType.Theory,
            SubMode = question.ExerciseType.ToString(),
            TheoryTopicId = question.TopicId,
            Outcome = validation.Outcome,
            VerificationMethod = verificationMethod,
            ResponseTimeMs = Math.Max(0, responseTimeMs),
            DetailsJson = JsonSerializer.Serialize(new { score = validation.Score, coverage = question.CoverageItemKey }),
            CreatedAtUtc = now
        };
        ApplyAttempt(skill, attempt);
        _coveredItems[(userId, question.TopicId)] = ReadCoverage(skill);
        return attempt;
    }

    public void RestoreCoverage(TheorySkill skill)
    {
        _coveredItems[(skill.UserId, skill.TheoryTopicId)] = ReadCoverage(skill);
    }

    private static HashSet<string> ReadCoverage(TheorySkill skill) =>
        new(JsonSerializer.Deserialize<string[]>(skill.CoveredItemsJson) ?? [], StringComparer.OrdinalIgnoreCase);

    public static void ApplyAttempt(TheorySkill skill, PracticeAttempt attempt)
    {
        if (attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
        {
            return;
        }

        new SpacedRepetitionScheduler().UpdateTheorySkill(skill, attempt.Outcome, attempt.ResponseTimeMs, attempt.CreatedAtUtc);
        skill.TotalAttempts++;
        if (attempt.ResponseTimeMs > 0)
        {
            skill.AverageResponseTimeMs += (attempt.ResponseTimeMs - skill.AverageResponseTimeMs) / skill.TotalAttempts;
        }

        HashSet<string> covered = ReadCoverage(skill);
        if (attempt.Outcome == AttemptOutcome.Correct)
        {
            double score = 1;
            try
            {
                using JsonDocument details = JsonDocument.Parse(attempt.DetailsJson ?? "{}");
                JsonElement root = details.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("score", out JsonElement value) && value.ValueKind == JsonValueKind.Number)
                    {
                        score = Math.Clamp(value.GetDouble(), 0, 1);
                    }

                    if (root.TryGetProperty("coverage", out JsonElement item) && item.ValueKind == JsonValueKind.String &&
                        item.GetString() is string key && !string.IsNullOrWhiteSpace(key) && covered.Add(key))
                    {
                        skill.CoveredItemsJson = JsonSerializer.Serialize(covered);
                    }
                }
            }
            catch (JsonException)
            {
                // Older attempts can contain free-form details.
            }

            skill.CorrectAttempts++;
            skill.MasteryScore = Math.Min(1, skill.MasteryScore + 0.20 * score);
        }
        else
        {
            skill.MasteryScore = Math.Max(0, skill.MasteryScore - 0.10);
        }

        int required = RequiredCoverageByTopic.GetValueOrDefault(attempt.TheoryTopicId ?? skill.TheoryTopicId, 4);
        if (skill.Status != TheoryTopicStatus.Completed)
        {
            skill.Status = skill.TotalAttempts >= 6 && skill.AccuracyRate >= 0.80 &&
                skill.MasteryScore >= 0.80 && covered.Count >= required
                ? TheoryTopicStatus.Completed
                : TheoryTopicStatus.InProgress;
        }
    }

    private static TheoryValidationResult AttachCorrectionContext(TheoryQuestion question, TheoryValidationResult result)
    {
        if (!string.IsNullOrEmpty(result.ExplanationText) &&
            (result.CorrectionFrequenciesHz.Count > 0 || question.TargetFrequenciesHz.Count == 0) &&
            (result.CorrectionFretboardPositions.Count > 0 || question.TargetFretboardPositions.Count == 0))
        {
            return result;
        }

        return new TheoryValidationResult
        {
            Outcome = result.Outcome,
            Score = result.Score,
            Feedback = result.Feedback,
            ExplanationText = string.IsNullOrEmpty(result.ExplanationText) ? question.ExplanationText : result.ExplanationText,
            CorrectionFrequenciesHz = result.CorrectionFrequenciesHz.Count > 0 ? result.CorrectionFrequenciesHz : question.TargetFrequenciesHz,
            CorrectionFretboardPositions = result.CorrectionFretboardPositions.Count > 0 ? result.CorrectionFretboardPositions : question.TargetFretboardPositions,
            RhythmTapEvaluation = result.RhythmTapEvaluation
        };
    }

    public static int GetSixteenthUnitsForTimeSignature(string? timeSignature) => timeSignature switch
    {
        "2/4" => 8,
        "3/4" => 12,
        "4/4" => 16,
        "6/8" => 12,
        _ => throw new ArgumentException($"Unsupported time signature '{timeSignature}'. Supported: 2/4, 3/4, 4/4, 6/8.", nameof(timeSignature))
    };

    private TheoryQuestion CreateFindNoteOnFretboard(
        string topicId,
        int maxFret,
        int? restrictedStringNumber,
        TheoryDifficultyTier tier)
    {
        var effectiveMaxFret = string.Equals(topicId, "theory-stage-2", StringComparison.OrdinalIgnoreCase)
            ? 0
            : Math.Max(0, maxFret);

        var (stringNum, fret, pc) = PickFretboardPosition(topicId, effectiveMaxFret, restrictedStringNumber, tier);
        var preferFlats = tier == TheoryDifficultyTier.Tier3_Full &&
                          _random.Next(2) == 0 &&
                          IsAccidental(pc);
        var symbol = NoteNameHelper.ToSymbol(pc, preferFlats);
        var russian = NoteNameHelper.ToRussianName(pc, preferFlats);
        var stringHint = restrictedStringNumber.HasValue ? $" на {restrictedStringNumber.Value}-й струне" : string.Empty;

        var targets = FindMatchingFretboardPositions(pc, effectiveMaxFret, restrictedStringNumber);
        var freqs = targets.Select(t => NoteNameHelper.MidiToFrequencyHz(t.MidiNote)).Distinct().ToList();
        var primary = targets[0];
        var coverageKey = effectiveMaxFret == 0
            ? $"open-string-{stringNum}"
            : restrictedStringNumber.HasValue
                ? $"s{restrictedStringNumber.Value}-pc-{pc}"
                : $"pc-{pc}";

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.FindNoteOnFretboard,
            DifficultyTier = tier,
            PromptText = $"Найдите ноту {symbol} ({russian}){stringHint}",
            CoverageItemKey = coverageKey,
            ExplanationText = $"Нота {symbol} ({russian}) звучит на {primary.StringNumber}-й струне, {primary.Fret}-м ладу.",
            TargetPitchClass = pc,
            TargetNoteSymbol = symbol,
            TargetRussianName = russian,
            RestrictedStringNumber = restrictedStringNumber,
            MaxFret = effectiveMaxFret,
            PreferFlats = preferFlats,
            TargetMidiNote = primary.MidiNote,
            TargetFrequencyHz = NoteNameHelper.MidiToFrequencyHz(primary.MidiNote),
            TargetFrequenciesHz = freqs,
            TargetFretboardPositions = targets
        };
    }

    private TheoryQuestion CreateIdentifyFretboardPosition(
        string topicId,
        int maxFret,
        int? restrictedStringNumber,
        TheoryDifficultyTier tier)
    {
        var effectiveMaxFret = string.Equals(topicId, "theory-stage-2", StringComparison.OrdinalIgnoreCase)
            ? 0
            : Math.Max(0, maxFret);

        var (stringNum, fret, pc) = PickFretboardPosition(topicId, effectiveMaxFret, restrictedStringNumber, tier);
        var midi = _tuning.GetMidiNote(stringNum, fret);
        var hz = NoteNameHelper.MidiToFrequencyHz(midi);
        var symbol = NoteNameHelper.ToSymbol(pc);
        var russian = NoteNameHelper.ToRussianName(pc);
        var coverageKey = effectiveMaxFret == 0
            ? $"open-string-{stringNum}"
            : $"pos-s{stringNum}-f{fret}";

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.IdentifyFretboardPosition,
            DifficultyTier = tier,
            PromptText = $"Какая нота звучит на {stringNum}-й струне, {fret}-м ладу?",
            CoverageItemKey = coverageKey,
            ExplanationText = $"На {stringNum}-й струне, {fret}-м ладу звучит нота {symbol} ({russian}).",
            HighlightedStringNumber = stringNum,
            HighlightedFret = fret,
            MaxFret = effectiveMaxFret,
            TargetPitchClass = pc,
            TargetNoteSymbol = symbol,
            TargetRussianName = russian,
            TargetMidiNote = midi,
            TargetFrequencyHz = hz,
            TargetFrequenciesHz = [hz],
            TargetFretboardPositions = [new FretboardPositionTarget(stringNum, fret, midi, pc)],
            Choices = BuildNoteSymbolChoices(symbol)
        };
    }

    private TheoryQuestion CreateReadNoteOnStaff(string topicId, TheoryDifficultyTier tier)
    {
        // Guitar standard treble range (sounding E3=52..E4=64 in Tier1; up to G4=67 in Tier2/3)
        int[] naturalPool = tier == TheoryDifficultyTier.Tier1_Basics
            ? [52, 53, 55, 57, 59, 60, 62, 64]
            : [52, 53, 55, 57, 59, 60, 62, 64, 65, 67];

        var soundingMidi = tier == TheoryDifficultyTier.Tier3_Full
            ? _random.Next(52, 68)
            : naturalPool[_random.Next(naturalPool.Length)];

        var prompt = BuildMelodyNotePrompt(0, soundingMidi, RhythmDurationKind.Quarter);
        var symbol = NoteNameHelper.ToSymbol(prompt.PitchClass);
        var russian = NoteNameHelper.ToRussianName(prompt.PitchClass);
        var hz = NoteNameHelper.MidiToFrequencyHz(soundingMidi);

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.ReadNoteOnStaff,
            DifficultyTier = tier,
            PromptText = "Определите ноту на нотном стане (скрипичный ключ)",
            CoverageItemKey = $"staff-{symbol}",
            ExplanationText = $"Это нота {symbol} ({russian}). На гитаре её удобно взять на {prompt.SuggestedString}-й струне, {prompt.SuggestedFret}-м ладу.",
            WrittenMidiNote = prompt.WrittenMidiNote,
            TargetMidiNote = soundingMidi,
            TargetFrequencyHz = hz,
            TargetFrequenciesHz = [hz],
            TargetFretboardPositions = [new FretboardPositionTarget(prompt.SuggestedString, prompt.SuggestedFret, soundingMidi, prompt.PitchClass)],
            StaffStepsFromE4 = prompt.StaffStepsFromE4,
            Accidental = prompt.Accidental,
            TargetPitchClass = prompt.PitchClass,
            TargetNoteSymbol = symbol,
            TargetRussianName = russian,
            Choices = BuildNoteSymbolChoices(symbol)
        };
    }

    private TheoryQuestion CreateTranslateRussianSymbol(string topicId, TheoryDifficultyTier tier)
    {
        PitchClass pc;
        if (tier == TheoryDifficultyTier.Tier1_Basics)
        {
            pc = NaturalPitchClasses[_random.Next(NaturalPitchClasses.Length)];
        }
        else if (tier == TheoryDifficultyTier.Tier2_Practice)
        {
            PitchClass[] tier2Pool =
            [
                PitchClass.C, PitchClass.D, PitchClass.E, PitchClass.F, PitchClass.G, PitchClass.A, PitchClass.B,
                PitchClass.CSharp, PitchClass.FSharp, PitchClass.GSharp
            ];
            pc = tier2Pool[_random.Next(tier2Pool.Length)];
        }
        else
        {
            pc = (PitchClass)_random.Next(12);
        }

        var preferFlats = tier == TheoryDifficultyTier.Tier3_Full && _random.Next(2) == 0 && IsAccidental(pc);
        var expectRussian = _random.Next(2) == 0;
        var symbol = NoteNameHelper.ToSymbol(pc, preferFlats);
        var russian = NoteNameHelper.ToRussianName(pc, preferFlats);
        var midi = 60 + (int)pc;
        var hz = NoteNameHelper.MidiToFrequencyHz(midi);

        var choices = expectRussian
            ? BuildRussianNoteChoices(russian, preferFlats)
            : BuildNoteSymbolChoices(symbol, preferFlats);

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.TranslateRussianSymbol,
            DifficultyTier = tier,
            PromptText = expectRussian
                ? $"Переведите буквенное обозначение «{symbol}» в слоговое (русское)"
                : $"Переведите слоговое название «{russian}» в буквенное обозначение",
            CoverageItemKey = $"translate-{pc}",
            ExplanationText = $"{symbol} соответствует слоговому названию «{russian}».",
            TargetPitchClass = pc,
            TargetNoteSymbol = symbol,
            TargetRussianName = russian,
            TargetMidiNote = midi,
            TargetFrequencyHz = hz,
            TargetFrequenciesHz = [hz],
            ExpectRussianAnswer = expectRussian,
            PreferFlats = preferFlats,
            Choices = choices
        };
    }

    private TheoryQuestion CreateIdentifyDuration(string topicId, TheoryDifficultyTier tier)
    {
        IReadOnlyList<RhythmDurationKind> pool = tier switch
        {
            TheoryDifficultyTier.Tier1_Basics =>
            [
                RhythmDurationKind.Whole,
                RhythmDurationKind.Half,
                RhythmDurationKind.Quarter,
                RhythmDurationKind.Eighth
            ],
            TheoryDifficultyTier.Tier2_Practice =>
            [
                RhythmDurationKind.Whole,
                RhythmDurationKind.Half,
                RhythmDurationKind.Quarter,
                RhythmDurationKind.Eighth,
                RhythmDurationKind.Sixteenth,
                RhythmDurationKind.WholeRest,
                RhythmDurationKind.HalfRest,
                RhythmDurationKind.QuarterRest,
                RhythmDurationKind.EighthRest
            ],
            _ => DurationCatalog.Keys.ToList()
        };

        var targetKind = pool[_random.Next(pool.Count)];
        var descriptor = DurationCatalog[targetKind];

        var choices = pool
            .Where(k => k != targetKind)
            .OrderBy(_ => _random.Next())
            .Take(3)
            .Append(targetKind)
            .OrderBy(_ => _random.Next())
            .Select(k => DurationCatalog[k].RussianName)
            .ToList();

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.IdentifyDuration,
            DifficultyTier = tier,
            PromptText = "Определите изображённую длительность ноты или паузы",
            CoverageItemKey = $"dur-{targetKind}",
            ExplanationText = $"{descriptor.RussianName} ({descriptor.Code}) длится {descriptor.BeatsInFourFour:0.##} долей в размере 4/4.",
            TargetDuration = targetKind,
            TargetFrequencyHz = 440.0,
            TargetFrequenciesHz = [440.0],
            Choices = choices
        };
    }

    private TheoryQuestion CreateBuildRhythmBar(string topicId, string? timeSignature, TheoryDifficultyTier tier)
    {
        string[] supported = tier switch
        {
            TheoryDifficultyTier.Tier1_Basics => ["2/4", "4/4"],
            TheoryDifficultyTier.Tier2_Practice => ["2/4", "3/4", "4/4"],
            _ => ["2/4", "3/4", "4/4", "6/8"]
        };

        string[] allValid = ["2/4", "3/4", "4/4", "6/8"];
        var selectedTs = timeSignature is not null && allValid.Contains(timeSignature)
            ? timeSignature
            : supported[_random.Next(supported.Length)];

        var units = GetSixteenthUnitsForTimeSignature(selectedTs);

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.BuildRhythmBar,
            DifficultyTier = tier,
            PromptText = $"Соберите такт в размере {selectedTs}",
            CoverageItemKey = $"bar-{selectedTs}",
            ExplanationText = $"В размере {selectedTs} сумма длительностей в такте должна быть ровно {units} шестнадцатых долей.",
            TimeSignature = selectedTs,
            RequiredSixteenthUnits = units,
            AvailableRhythmTokens = AllRhythmTokens
        };
    }

    private TheoryQuestion CreateEvaluateRhythmTap(
        string topicId,
        string timeSignature,
        int targetBpm,
        TheoryDifficultyTier tier)
    {
        var pattern = timeSignature switch
        {
            "3/4" => new[] { RhythmDurationKind.Quarter, RhythmDurationKind.Quarter, RhythmDurationKind.Quarter },
            "2/4" => new[] { RhythmDurationKind.Quarter, RhythmDurationKind.Eighth, RhythmDurationKind.Eighth },
            "6/8" => new[] { RhythmDurationKind.Eighth, RhythmDurationKind.Eighth, RhythmDurationKind.Eighth, RhythmDurationKind.Eighth, RhythmDurationKind.Eighth, RhythmDurationKind.Eighth },
            _ => tier == TheoryDifficultyTier.Tier1_Basics
                ? new[] { RhythmDurationKind.Quarter, RhythmDurationKind.Quarter, RhythmDurationKind.Quarter, RhythmDurationKind.Quarter }
                : new[] { RhythmDurationKind.Quarter, RhythmDurationKind.Eighth, RhythmDurationKind.Eighth, RhythmDurationKind.Quarter, RhythmDurationKind.Quarter }
        };

        var expectedTimes = ComputeExpectedTapTimesMs(pattern, targetBpm);

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.EvaluateRhythmTap,
            DifficultyTier = tier,
            PromptText = $"Простучите ритм в темпе {targetBpm} BPM ({timeSignature})",
            CoverageItemKey = $"tap-{timeSignature}-{targetBpm}",
            ExplanationText = $"В размере {timeSignature} при {targetBpm} BPM одна четвертная доля длится {60_000.0 / targetBpm:F0} мс.",
            TimeSignature = timeSignature,
            TargetBpm = targetBpm,
            TargetRhythmPattern = pattern,
            ExpectedTapTimesMs = expectedTimes,
            TapToleranceMs = 90.0
        };
    }

    private TheoryQuestion CreateReadShortMelody(string topicId, TheoryDifficultyTier tier)
    {
        int[] scaleMidis = tier == TheoryDifficultyTier.Tier1_Basics
            ? [55, 57, 59, 60, 62, 64]
            : [55, 57, 59, 60, 62, 64, 65, 67];

        var notes = new List<MelodyNotePrompt>(4);
        var startIdx = _random.Next(scaleMidis.Length);

        for (var i = 0; i < 4; i++)
        {
            int midi;
            if (tier == TheoryDifficultyTier.Tier1_Basics && i > 0)
            {
                var step = _random.Next(-1, 2);
                startIdx = Math.Clamp(startIdx + step, 0, scaleMidis.Length - 1);
                midi = scaleMidis[startIdx];
            }
            else
            {
                midi = scaleMidis[_random.Next(scaleMidis.Length)];
            }

            notes.Add(BuildMelodyNotePrompt(i, midi, RhythmDurationKind.Quarter));
        }

        var noteListText = string.Join(" – ", notes.Select(n => NoteNameHelper.ToSymbol(n.PitchClass)));

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.ReadShortMelody,
            DifficultyTier = tier,
            PromptText = "Прочитайте короткую мелодию по нотному стану (4 ноты)",
            CoverageItemKey = $"melody-{noteListText}",
            ExplanationText = $"Ноты мелодии слева направо: {noteListText}.",
            MelodyNotes = notes,
            TargetFrequenciesHz = notes.Select(n => NoteNameHelper.MidiToFrequencyHz(n.SoundingMidiNote)).ToList(),
            TargetFretboardPositions = notes.Select(n => new FretboardPositionTarget(n.SuggestedString, n.SuggestedFret, n.SoundingMidiNote, n.PitchClass)).ToList()
        };
    }

    private TheoryQuestion CreatePlaySingleNote(
        string topicId,
        int maxFret,
        int? restrictedStringNumber,
        TheoryDifficultyTier tier)
    {
        var effectiveMaxFret = string.Equals(topicId, "theory-stage-2", StringComparison.OrdinalIgnoreCase)
            ? 0
            : Math.Max(0, Math.Min(maxFret, 12));

        var (stringNum, fret, pc) = PickFretboardPosition(topicId, effectiveMaxFret, restrictedStringNumber, tier);
        var midi = _tuning.GetMidiNote(stringNum, fret);
        var hz = NoteNameHelper.MidiToFrequencyHz(midi);
        var symbol = NoteNameHelper.FormatMidiNote(midi);
        var russian = NoteNameHelper.ToRussianName(pc);
        var coverageKey = effectiveMaxFret == 0
            ? $"open-string-{stringNum}"
            : $"play-s{stringNum}-f{fret}";

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.PlaySingleNote,
            DifficultyTier = tier,
            PromptText = $"Сыграйте ноту {symbol} ({russian}) — {stringNum}-я струна, {fret}-й лад",
            CoverageItemKey = coverageKey,
            ExplanationText = $"Нота {symbol} ({russian}) находится на {stringNum}-й струне, {fret}-м ладу ({hz:F1} Гц).",
            TargetMidiNote = midi,
            TargetPitchClass = pc,
            TargetNoteSymbol = symbol,
            TargetRussianName = russian,
            TargetFrequencyHz = hz,
            TargetFrequenciesHz = [hz],
            TargetFretboardPositions = [new FretboardPositionTarget(stringNum, fret, midi, pc)],
            MaxFret = effectiveMaxFret,
            HighlightedStringNumber = stringNum,
            HighlightedFret = fret
        };
    }

    private sealed record FormulaSpec(
        string Id,
        string DisplayName,
        string FormulaText,
        int[] Semitones,
        bool PreferFlats);

    private static readonly FormulaSpec[] Stage9Formulas =
    [
        new("m3", "Малая терция (м3)", "1–b3 (3 полутона)", [0, 3], true),
        new("M3", "Большая терция (б3)", "1–3 (4 полутона)", [0, 4], false),
        new("P5", "Чистая квинта (ч5)", "1–5 (7 полутонов)", [0, 7], false),
        new("P8", "Чистая октава (ч8)", "1–8 (12 полутонов)", [0, 12], false),
        new("Major", "Мажорное трезвучие", "1–3–5", [0, 4, 7], false),
        new("Minor", "Минорное трезвучие", "1–b3–5", [0, 3, 7], true),
        new("Dom7", "Доминантсептаккорд (7)", "1–3–5–b7", [0, 4, 7, 10], true)
    ];

    private TheoryQuestion CreateIdentifyIntervalOrChordFormula(string topicId, TheoryDifficultyTier tier)
    {
        var pool = tier == TheoryDifficultyTier.Tier1_Basics
            ? Stage9Formulas.Where(f => f.Id != "Dom7").ToArray()
            : Stage9Formulas;

        var spec = pool[_random.Next(pool.Length)];
        var rootPc = PickStage9Root(tier);
        bool preferFlats = PreferFormulaFlats(rootPc, spec);
        var rootSymbol = NoteNameHelper.ToSymbol(rootPc, preferFlats);
        var rootMidi = 48 + (int)rootPc; // C3..B3 comfortable guitar range

        var midis = spec.Semitones.Select(s => rootMidi + s).ToList();
        var noteSymbols = midis.Select(m => NoteNameHelper.ToSymbol(NoteNameHelper.MidiToPitchClass(m), preferFlats)).ToList();
        var freqs = midis.Select(m => NoteNameHelper.MidiToFrequencyHz(m)).ToList();
        var positions = MapMidiNotesToFretboard(midis);

        var choices = pool
            .Where(f => f.Id != spec.Id)
            .OrderBy(_ => _random.Next())
            .Take(3)
            .Append(spec)
            .OrderBy(_ => _random.Next())
            .Select(f => f.DisplayName)
            .ToList();

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.IdentifyIntervalOrChordFormula,
            DifficultyTier = tier,
            PromptText = $"Какой интервал или аккорд образуют ноты {string.Join(" – ", noteSymbols)} от тоники {rootSymbol}?",
            CoverageItemKey = $"formula-{spec.Id}",
            ExplanationText = $"{spec.DisplayName} от {rootSymbol} строится по формуле {spec.FormulaText}: {string.Join(" – ", noteSymbols)}.",
            TargetPitchClass = rootPc,
            TargetNoteSymbol = rootSymbol,
            TargetRussianName = NoteNameHelper.ToRussianName(rootPc),
            FormulaText = spec.FormulaText,
            TargetChordOrIntervalName = spec.DisplayName,
            TargetMidiNote = rootMidi,
            TargetFrequencyHz = freqs[0],
            TargetMidiNotes = midis,
            TargetFrequenciesHz = freqs,
            TargetFretboardPositions = positions,
            Choices = choices
        };
    }

    private TheoryQuestion CreateBuildChordFormula(string topicId, TheoryDifficultyTier tier)
    {
        var chordPool = tier == TheoryDifficultyTier.Tier1_Basics
            ? Stage9Formulas.Where(f => f.Id is "Major" or "Minor").ToArray()
            : Stage9Formulas.Where(f => f.Id is "Major" or "Minor" or "Dom7" or "P5").ToArray();

        var spec = chordPool[_random.Next(chordPool.Length)];
        var rootPc = PickStage9Root(tier);
        bool preferFlats = PreferFormulaFlats(rootPc, spec);
        var rootSymbol = NoteNameHelper.ToSymbol(rootPc, preferFlats);
        var rootMidi = 48 + (int)rootPc;

        var midis = spec.Semitones.Select(s => rootMidi + s).ToList();
        var expectedTokens = midis
            .Select(m => NoteNameHelper.ToSymbol(NoteNameHelper.MidiToPitchClass(m), preferFlats))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var distractors = Enum.GetValues<PitchClass>()
            .Select(pc => NoteNameHelper.ToSymbol(pc, preferFlats))
            .Where(sym => !expectedTokens.Contains(sym, StringComparer.OrdinalIgnoreCase))
            .OrderBy(_ => _random.Next())
            .Take(Math.Max(4, 8 - expectedTokens.Count))
            .ToList();

        var availableTokens = expectedTokens
            .Concat(distractors)
            .OrderBy(_ => _random.Next())
            .ToList();

        var freqs = midis.Select(m => NoteNameHelper.MidiToFrequencyHz(m)).ToList();
        var positions = MapMidiNotesToFretboard(midis);

        return new TheoryQuestion
        {
            TopicId = topicId,
            ExerciseType = TheoryExerciseType.BuildChordFormula,
            DifficultyTier = tier,
            PromptText = $"Соберите «{spec.DisplayName}» от ноты {rootSymbol} (формула {spec.FormulaText})",
            CoverageItemKey = $"build-{spec.Id}-{rootSymbol}",
            ExplanationText = $"{spec.DisplayName} от {rootSymbol} ({spec.FormulaText}) состоит из нот: {string.Join(" – ", expectedTokens)}.",
            TargetPitchClass = rootPc,
            TargetNoteSymbol = rootSymbol,
            TargetRussianName = NoteNameHelper.ToRussianName(rootPc),
            FormulaText = spec.FormulaText,
            TargetChordOrIntervalName = spec.DisplayName,
            TargetMidiNote = rootMidi,
            TargetFrequencyHz = freqs[0],
            TargetMidiNotes = midis,
            TargetFrequenciesHz = freqs,
            TargetFretboardPositions = positions,
            AvailableNoteTokens = availableTokens,
            ExpectedNoteTokens = expectedTokens
        };
    }

    private static bool PreferFormulaFlats(PitchClass root, FormulaSpec formula) =>
        root switch
        {
            PitchClass.F or PitchClass.DSharp or PitchClass.ASharp => true,
            PitchClass.CSharp or PitchClass.GSharp => formula.Id is not ("Minor" or "m3"),
            PitchClass.C => formula.PreferFlats,
            PitchClass.G => formula.Id is "Minor" or "m3",
            _ => false
        };

    private PitchClass PickStage9Root(TheoryDifficultyTier tier)
    {
        if (tier == TheoryDifficultyTier.Tier1_Basics)
        {
            PitchClass[] basicRoots = [PitchClass.C, PitchClass.D, PitchClass.E, PitchClass.G, PitchClass.A];
            return basicRoots[_random.Next(basicRoots.Length)];
        }

        if (tier == TheoryDifficultyTier.Tier2_Practice)
        {
            return NaturalPitchClasses[_random.Next(NaturalPitchClasses.Length)];
        }

        return (PitchClass)_random.Next(12);
    }

    private IReadOnlyList<FretboardPositionTarget> MapMidiNotesToFretboard(IReadOnlyList<int> midis)
    {
        var result = new List<FretboardPositionTarget>(midis.Count);
        foreach (var midi in midis)
        {
            var pc = NoteNameHelper.MidiToPitchClass(midi);
            FretboardPositionTarget? best = null;
            for (int s = 1; s <= _tuning.StringCount; s++)
            {
                var fret = midi - _tuning.GetOpenMidiNote(s);
                if (fret >= 0 && fret <= 12)
                {
                    best = new FretboardPositionTarget(s, fret, midi, pc);
                    break;
                }
            }

            if (best is not null)
            {
                result.Add(best);
            }
        }

        return result;
    }

    private (int StringNumber, int Fret, PitchClass PitchClass) PickFretboardPosition(
        string topicId,
        int maxFret,
        int? restrictedStringNumber,
        TheoryDifficultyTier tier)
    {
        var requireNatural = tier == TheoryDifficultyTier.Tier1_Basics &&
                             string.Equals(topicId, "theory-stage-3", StringComparison.OrdinalIgnoreCase);

        var candidates = new List<(int StringNum, int Fret, PitchClass Pc)>();
        var minString = restrictedStringNumber ?? 1;
        var maxString = restrictedStringNumber ?? _tuning.StringCount;

        for (var s = minString; s <= maxString; s++)
        {
            for (var f = 0; f <= maxFret; f++)
            {
                var pc = _tuning.GetPitchClass(s, f);
                if (requireNatural && IsAccidental(pc))
                {
                    continue;
                }

                candidates.Add((s, f, pc));
            }
        }

        if (candidates.Count == 0)
        {
            var s = restrictedStringNumber ?? _random.Next(1, _tuning.StringCount + 1);
            var f = maxFret <= 0 ? 0 : _random.Next(0, maxFret + 1);
            return (s, f, _tuning.GetPitchClass(s, f));
        }

        return candidates[_random.Next(candidates.Count)];
    }

    private IReadOnlyList<FretboardPositionTarget> FindMatchingFretboardPositions(
        PitchClass targetPc,
        int maxFret,
        int? restrictedStringNumber)
    {
        var matches = new List<FretboardPositionTarget>();
        var minString = restrictedStringNumber ?? 1;
        var maxString = restrictedStringNumber ?? _tuning.StringCount;

        for (var s = maxString; s >= minString; s--)
        {
            for (var f = 0; f <= maxFret; f++)
            {
                var midi = _tuning.GetMidiNote(s, f);
                if (NoteNameHelper.MidiToPitchClass(midi) == targetPc)
                {
                    matches.Add(new FretboardPositionTarget(s, f, midi, targetPc));
                }
            }
        }

        return matches;
    }

    private static bool IsAccidental(PitchClass pc) =>
        pc is PitchClass.CSharp or PitchClass.DSharp or PitchClass.FSharp or PitchClass.GSharp or PitchClass.ASharp;

    private TheoryValidationResult ValidateFindNoteOnFretboard(TheoryQuestion question, TheoryAnswer answer)
    {
        if (!answer.StringNumber.HasValue || !answer.Fret.HasValue ||
            answer.StringNumber.Value < 1 || answer.StringNumber.Value > _tuning.StringCount ||
            answer.Fret.Value < 0 || answer.Fret.Value > question.MaxFret)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Incorrect,
                Score = 0,
                Feedback = $"Укажите позицию в пределах ладов 0–{question.MaxFret}."
            };
        }

        if (question.RestrictedStringNumber.HasValue && answer.StringNumber.Value != question.RestrictedStringNumber.Value)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Incorrect,
                Score = 0,
                Feedback = $"Нужна позиция на {question.RestrictedStringNumber.Value}-й струне."
            };
        }

        var actualPc = _tuning.GetPitchClass(answer.StringNumber.Value, answer.Fret.Value);
        if (actualPc == question.TargetPitchClass)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Correct,
                Score = 1.0,
                Feedback = $"Верно! На {answer.StringNumber.Value}-й струне, {answer.Fret.Value}-м ладу звучит {question.TargetNoteSymbol}."
            };
        }

        return new TheoryValidationResult
        {
            Outcome = AttemptOutcome.Incorrect,
            Score = 0,
            Feedback = $"На {answer.StringNumber.Value}-й струне, {answer.Fret.Value}-м ладу звучит {NoteNameHelper.ToSymbol(actualPc)}, а нужна {question.TargetNoteSymbol}."
        };
    }

    private static TheoryValidationResult ValidateNoteNameAnswer(
        TheoryQuestion question,
        TheoryAnswer answer,
        bool enforceDirection)
    {
        if (string.IsNullOrWhiteSpace(answer.TextAnswer) || !question.TargetPitchClass.HasValue)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Incorrect,
                Score = 0,
                Feedback = "Ответ не распознан."
            };
        }

        var trimmed = answer.TextAnswer.Trim();
        if (enforceDirection)
        {
            var hasCyrillic = trimmed.Any(c => c is >= 'А' and <= 'я' or 'Ё' or 'ё');
            if (question.ExpectRussianAnswer && !hasCyrillic)
            {
                return new TheoryValidationResult
                {
                    Outcome = AttemptOutcome.Incorrect,
                    Score = 0,
                    Feedback = $"Ожидалось слоговое название на русском (например, «{question.TargetRussianName}»)."
                };
            }

            if (!question.ExpectRussianAnswer && hasCyrillic)
            {
                return new TheoryValidationResult
                {
                    Outcome = AttemptOutcome.Incorrect,
                    Score = 0,
                    Feedback = $"Ожидалось буквенное обозначение (например, «{question.TargetNoteSymbol}»)."
                };
            }
        }

        if (NoteNameHelper.TryParsePitchClass(trimmed, out var actualPc) && actualPc == question.TargetPitchClass.Value)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Correct,
                Score = 1.0,
                Feedback = $"Верно: {question.TargetNoteSymbol} ({question.TargetRussianName})."
            };
        }

        return new TheoryValidationResult
        {
            Outcome = AttemptOutcome.Incorrect,
            Score = 0,
            Feedback = $"Неверно. Правильный ответ: {question.TargetNoteSymbol} ({question.TargetRussianName})."
        };
    }

    private static TheoryValidationResult ValidateDuration(TheoryQuestion question, TheoryAnswer answer)
    {
        if (!question.TargetDuration.HasValue)
        {
            throw new InvalidOperationException("TargetDuration is missing on IdentifyDuration question.");
        }

        var expectedDescriptor = DurationCatalog[question.TargetDuration.Value];
        var matched = answer.SelectedDuration.HasValue
            ? answer.SelectedDuration.Value == question.TargetDuration.Value
            : string.Equals(answer.TextAnswer?.Trim(), expectedDescriptor.RussianName, StringComparison.OrdinalIgnoreCase) ||
              string.Equals(answer.TextAnswer?.Trim(), expectedDescriptor.Code, StringComparison.OrdinalIgnoreCase);

        return new TheoryValidationResult
        {
            Outcome = matched ? AttemptOutcome.Correct : AttemptOutcome.Incorrect,
            Score = matched ? 1.0 : 0.0,
            Feedback = matched
                ? $"Верно: {expectedDescriptor.RussianName}."
                : $"Неверно. Это {expectedDescriptor.RussianName}."
        };
    }

    private static TheoryValidationResult ValidateRhythmBar(TheoryQuestion question, TheoryAnswer answer)
    {
        if (answer.RhythmBarSequence is null || answer.RhythmBarSequence.Count == 0)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Incorrect,
                Score = 0,
                Feedback = "Такт пуст. Добавьте ноты или паузы."
            };
        }

        var actualUnits = answer.RhythmBarSequence.Sum(k => DurationCatalog[k].SixteenthUnits);
        if (actualUnits == question.RequiredSixteenthUnits)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Correct,
                Score = 1.0,
                Feedback = $"Отлично! Такт {question.TimeSignature} заполнен полностью."
            };
        }

        var relation = actualUnits < question.RequiredSixteenthUnits ? "недобор" : "перебор";
        return new TheoryValidationResult
        {
            Outcome = AttemptOutcome.Incorrect,
            Score = 0,
            Feedback = $"В размере {question.TimeSignature} требуется {question.RequiredSixteenthUnits}/16 долей, сейчас {actualUnits}/16 ({relation})."
        };
    }

    private static TheoryValidationResult ValidateRhythmTap(TheoryQuestion question, TheoryAnswer answer)
    {
        var expected = question.ExpectedTapTimesMs;
        var actual = answer.TapTimestampsMs ?? [];

        if (actual.Count == 0)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Incorrect,
                Score = 0,
                Feedback = "Нажатия не зафиксированы.",
                RhythmTapEvaluation = new RhythmTapEvaluation
                {
                    IsCorrect = false,
                    ExpectedTapCount = expected.Count,
                    ActualTapCount = 0
                }
            };
        }

        // Align relative to first tap so human start offset doesn't fail an accurate steady rhythm
        var startOffset = actual[0] - expected[0];
        var minCount = Math.Min(expected.Count, actual.Count);
        var errors = new List<double>(minCount);
        for (var i = 0; i < minCount; i++)
        {
            errors.Add((actual[i] - startOffset) - expected[i]);
        }

        var maxAbs = errors.Max(Math.Abs);
        var meanAbs = errors.Average(Math.Abs);
        var countMatches = actual.Count == expected.Count;
        var inToleranceCount = errors.Count(e => Math.Abs(e) <= question.TapToleranceMs);
        var accuracy = expected.Count > 0 && countMatches
            ? (double)inToleranceCount / expected.Count * Math.Clamp(1.0 - (meanAbs / (question.TapToleranceMs * 2.0)), 0.0, 1.0)
            : 0.0;

        var isCorrect = countMatches && maxAbs <= question.TapToleranceMs;

        return new TheoryValidationResult
        {
            Outcome = isCorrect ? AttemptOutcome.Correct : AttemptOutcome.Incorrect,
            Score = isCorrect ? Math.Max(0.7, accuracy) : accuracy,
            Feedback = isCorrect
                ? $"Ритм ровный! Среднее отклонение {meanAbs:F0} мс."
                : !countMatches
                    ? $"Ожидалось {expected.Count} ударов, зафиксировано {actual.Count}."
                    : $"Слишком большое отклонение темпа (макс. {maxAbs:F0} мс при допуске {question.TapToleranceMs:F0} мс).",
            RhythmTapEvaluation = new RhythmTapEvaluation
            {
                IsCorrect = isCorrect,
                AccuracyScore = accuracy,
                MeanAbsErrorMs = meanAbs,
                MaxAbsErrorMs = maxAbs,
                PerTapOffsetsMs = errors,
                ExpectedTapCount = expected.Count,
                ActualTapCount = actual.Count
            }
        };
    }

    private static TheoryValidationResult ValidateShortMelody(TheoryQuestion question, TheoryAnswer answer)
    {
        var expectedNotes = question.MelodyNotes;
        var userNotes = answer.MelodyNoteAnswers;

        if (userNotes is null || userNotes.Count != expectedNotes.Count)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Incorrect,
                Score = 0,
                Feedback = $"Необходимо указать {expectedNotes.Count} нот."
            };
        }

        var matched = 0;
        for (var i = 0; i < expectedNotes.Count; i++)
        {
            if (NoteNameHelper.TryParsePitchClass(userNotes[i], out var pc) && pc == expectedNotes[i].PitchClass)
            {
                matched++;
            }
        }

        var score = (double)matched / expectedNotes.Count;
        var isCorrect = matched == expectedNotes.Count;

        return new TheoryValidationResult
        {
            Outcome = isCorrect ? AttemptOutcome.Correct : AttemptOutcome.Incorrect,
            Score = score,
            Feedback = isCorrect
                ? "Вся мелодия прочитана без ошибок!"
                : $"Верно определено {matched} из {expectedNotes.Count} нот."
        };
    }

    private static TheoryValidationResult ValidatePlaySingleNote(TheoryQuestion question, TheoryAnswer answer)
    {
        if (answer.ManualConfirmation.HasValue)
        {
            return new TheoryValidationResult
            {
                Outcome = answer.ManualConfirmation.Value ? AttemptOutcome.Correct : AttemptOutcome.Incorrect,
                Score = answer.ManualConfirmation.Value ? 1.0 : 0.0,
                Feedback = answer.ManualConfirmation.Value ? "Подтверждено вручную." : "Отмечено как ошибка."
            };
        }

        if (!answer.DetectedFrequencyHz.HasValue || answer.DetectedFrequencyHz.Value <= 0)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.NoSignal,
                Score = 0,
                Feedback = "Звук не обнаружен."
            };
        }

        if (answer.AudioConfidence.HasValue && answer.AudioConfidence.Value < 0.45)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.LowConfidence,
                Score = 0,
                Feedback = "Низкая уверенность распознавания высоты звука — повторите щипок."
            };
        }

        if (!question.TargetMidiNote.HasValue)
        {
            throw new InvalidOperationException("TargetMidiNote is missing on PlaySingleNote question.");
        }

        var cents = Math.Abs(NoteNameHelper.CalculateCentsOffset(answer.DetectedFrequencyHz.Value, question.TargetMidiNote.Value));
        if (cents <= question.CentsTolerance)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Correct,
                Score = 1.0,
                Feedback = $"Нота сыграна чисто (отклонение {cents:F1} цента)!"
            };
        }

        var detectedMidi = (int)Math.Round(NoteNameHelper.FrequencyHzToMidi(answer.DetectedFrequencyHz.Value));
        return new TheoryValidationResult
        {
            Outcome = AttemptOutcome.Incorrect,
            Score = 0,
            Feedback = $"Прозвучала нота {NoteNameHelper.FormatMidiNote(detectedMidi)}, а требовалась {question.TargetNoteSymbol}."
        };
    }

    private static TheoryValidationResult ValidateIntervalOrChordFormula(TheoryQuestion question, TheoryAnswer answer)
    {
        var expectedName = question.TargetChordOrIntervalName ?? string.Empty;
        var expectedFormula = question.FormulaText ?? string.Empty;
        var text = answer.TextAnswer?.Trim() ?? string.Empty;

        var matched = !string.IsNullOrWhiteSpace(text) &&
                      (string.Equals(text, expectedName, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(text, expectedFormula, StringComparison.OrdinalIgnoreCase));

        return new TheoryValidationResult
        {
            Outcome = matched ? AttemptOutcome.Correct : AttemptOutcome.Incorrect,
            Score = matched ? 1.0 : 0.0,
            Feedback = matched
                ? $"Верно: {expectedName} ({expectedFormula})."
                : $"Неверно. Правильный ответ: {expectedName} ({expectedFormula})."
        };
    }

    private static TheoryValidationResult ValidateBuildChordFormula(TheoryQuestion question, TheoryAnswer answer)
    {
        var expectedPitchClasses = question.ExpectedNoteTokens
            .Select(t => NoteNameHelper.TryParsePitchClass(t, out var pc) ? pc : (PitchClass?)null)
            .Where(pc => pc.HasValue)
            .Select(pc => pc!.Value)
            .ToHashSet();

        if (expectedPitchClasses.Count == 0)
        {
            throw new InvalidOperationException("ExpectedNoteTokens is missing on BuildChordFormula question.");
        }

        var selectedTokens = answer.SelectedNoteTokens ?? [];
        if (selectedTokens.Count == 0)
        {
            return new TheoryValidationResult
            {
                Outcome = AttemptOutcome.Incorrect,
                Score = 0.0,
                Feedback = "Выберите ноты, входящие в формулу."
            };
        }

        var actualPitchClasses = new HashSet<PitchClass>();
        foreach (var token in selectedTokens)
        {
            if (NoteNameHelper.TryParsePitchClass(token, out var pc))
            {
                actualPitchClasses.Add(pc);
            }
        }

        var isExactMatch = actualPitchClasses.SetEquals(expectedPitchClasses);
        var overlapCount = actualPitchClasses.Count(pc => expectedPitchClasses.Contains(pc));
        var extraCount = actualPitchClasses.Count(pc => !expectedPitchClasses.Contains(pc));
        var partialScore = Math.Clamp((double)(overlapCount - extraCount) / expectedPitchClasses.Count, 0.0, 1.0);

        return new TheoryValidationResult
        {
            Outcome = isExactMatch ? AttemptOutcome.Correct : AttemptOutcome.Incorrect,
            Score = isExactMatch ? 1.0 : partialScore,
            Feedback = isExactMatch
                ? $"Отлично! {question.TargetChordOrIntervalName} = {string.Join(" – ", question.ExpectedNoteTokens)}."
                : $"Ожидались ноты: {string.Join(" – ", question.ExpectedNoteTokens)} ({question.FormulaText})."
        };
    }

    public static IReadOnlyList<double> ComputeExpectedTapTimesMs(IReadOnlyList<RhythmDurationKind> pattern, int bpm)
    {
        if (bpm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bpm));
        }

        var quarterMs = 60_000.0 / bpm;
        var times = new List<double>(pattern.Count);
        var currentMs = 0.0;

        foreach (var kind in pattern)
        {
            var descriptor = DurationCatalog[kind];
            if (!descriptor.IsRest)
            {
                times.Add(currentMs);
            }

            currentMs += descriptor.BeatsInFourFour * quarterMs;
        }

        return times;
    }

    private MelodyNotePrompt BuildMelodyNotePrompt(int index, int soundingMidi, RhythmDurationKind duration)
    {
        var writtenMidi = soundingMidi + 12; // Guitar treble clef transposes down an octave
        var pc = NoteNameHelper.MidiToPitchClass(writtenMidi);
        var isSharp = !NaturalSemitones.Contains((int)pc);
        var naturalMidi = isSharp ? writtenMidi - 1 : writtenMidi;
        var stepFromE4 = DiatonicStep(naturalMidi) - DiatonicStep(64); // E4 = MIDI 64

        // Find easiest position on guitar (lowest fret between 0 and 5)
        var bestString = 1;
        var bestFret = 0;
        var minFret = int.MaxValue;
        for (var s = 1; s <= _tuning.StringCount; s++)
        {
            var fret = soundingMidi - _tuning.GetOpenMidiNote(s);
            if (fret >= 0 && fret <= 15 && fret < minFret)
            {
                minFret = fret;
                bestString = s;
                bestFret = fret;
            }
        }

        return new MelodyNotePrompt(
            index,
            writtenMidi,
            soundingMidi,
            pc,
            stepFromE4,
            isSharp ? "#" : string.Empty,
            duration,
            bestString,
            bestFret);
    }

    private static int DiatonicStep(int naturalMidi)
    {
        var octave = (naturalMidi / 12) - 1;
        var pc = ((naturalMidi % 12) + 12) % 12;
        var letterIndex = Array.IndexOf(NaturalSemitones, pc);
        if (letterIndex < 0)
        {
            letterIndex = Array.IndexOf(NaturalSemitones, pc - 1);
        }

        return (octave * 7) + letterIndex;
    }

    private IReadOnlyList<string> BuildNoteSymbolChoices(string correctSymbol, bool preferFlats = false)
    {
        var all = Enum.GetValues<PitchClass>()
            .Select(pc => NoteNameHelper.ToSymbol(pc, preferFlats))
            .Where(s => !string.Equals(s, correctSymbol, StringComparison.OrdinalIgnoreCase))
            .OrderBy(_ => _random.Next())
            .Take(3)
            .Append(correctSymbol)
            .OrderBy(_ => _random.Next())
            .ToList();

        return all;
    }

    private IReadOnlyList<string> BuildRussianNoteChoices(string correctRussian, bool preferFlats = false)
    {
        var all = Enum.GetValues<PitchClass>()
            .Select(pc => NoteNameHelper.ToRussianName(pc, preferFlats))
            .Where(s => !string.Equals(s, correctRussian, StringComparison.OrdinalIgnoreCase))
            .OrderBy(_ => _random.Next())
            .Take(3)
            .Append(correctRussian)
            .OrderBy(_ => _random.Next())
            .ToList();

        return all;
    }
}
