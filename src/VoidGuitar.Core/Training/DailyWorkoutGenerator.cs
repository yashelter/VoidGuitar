using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Training;

public sealed class DailyWorkoutRequest
{
    public Guid UserId { get; init; }
    public int TotalMinutes { get; init; } = 20;
    public DateOnly? PlanDate { get; init; }
    public UserSettings? UserSettings { get; init; }
    public IReadOnlyList<Chord>? CatalogChords { get; init; }
    public IReadOnlyList<ChordSkill>? ChordSkills { get; init; }
    public IReadOnlyList<ChordTransitionSkill>? TransitionSkills { get; init; }
    public IReadOnlyList<TheorySkill>? TheorySkills { get; init; }
    public IReadOnlyList<Exercise>? Exercises { get; init; }
    public IReadOnlyList<ExerciseProgress>? ExerciseProgresses { get; init; }
    public IReadOnlyList<Song>? Songs { get; init; }
    public DateTimeOffset? NowUtc { get; init; }
}

public sealed record TransitionDeltaReport(
    string FromChordId,
    string ToChordId,
    double PreviousMedianMs,
    double SessionMedianMs,
    double DeltaMs,
    int? PreviousBpm,
    int? NewBpm,
    string HeadlineText);

public sealed record ExerciseTempoDeltaReport(
    string ExerciseId,
    int PreviousBpm,
    int CurrentBpm,
    int DeltaBpm);

public sealed class DailyWorkoutSummary
{
    public Guid PlanId { get; init; }
    public int ActualDurationMinutes { get; init; }
    public int CompletedBlocksCount { get; init; }
    public int SkippedBlocksCount { get; init; }
    public int TotalBlocksCount { get; init; }
    public int TotalAttempts { get; init; }
    public int SuccessfulAttempts { get; init; }
    public double OverallAccuracyPercent { get; init; }
    public IReadOnlyList<TransitionDeltaReport> TransitionImprovements { get; init; } = [];
    public IReadOnlyList<ExerciseTempoDeltaReport> ExerciseTempoChanges { get; init; } = [];
    public IReadOnlyList<string> Highlights { get; init; } = [];
}

/// <summary>
/// Generates balanced daily practice plans ("Тренировка на сегодня") for 10/15/20/30/N minutes
/// with dynamic time redistribution when active songs or weak transitions are absent (Spec 11.1-11.4, T4.1).
/// </summary>
public sealed class DailyWorkoutGenerator
{
    private readonly AdaptiveMaterialSelector _materialSelector = new();

    public PracticePlan GeneratePlan(DailyWorkoutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TotalMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request.TotalMinutes), "Workout duration must be positive.");
        }

        var now = request.NowUtc ?? DateTimeOffset.UtcNow;
        var planDate = request.PlanDate ?? DateOnly.FromDateTime(now.LocalDateTime);
        var catalogChords = request.CatalogChords is { Count: > 0 } ? request.CatalogChords : DefaultChordCatalog.All;
        var exercises = request.Exercises is { Count: > 0 } ? request.Exercises : DefaultExerciseCatalog.All;

        var activeSongs = (request.Songs ?? [])
            .Where(s => s.Status is SongLearningStatus.Learning
                or SongLearningStatus.CanPlaySlowly
                or SongLearningStatus.NeedsReview
                or SongLearningStatus.WantToLearn)
            .OrderBy(s => s.Status == SongLearningStatus.Learning ? 0 : 1)
            .ThenBy(s => s.Difficulty)
            .ToList();

        var activeSongChords = activeSongs
            .SelectMany(s => s.ChordSymbols)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var candidates = new List<BlockCandidate>();

        // 1. Warmup (Exercises) — always present
        var warmupExercise = SelectWarmupExercise(exercises, request.ExerciseProgresses ?? []);
        candidates.Add(new BlockCandidate(
            Weight: 0.15,
            Priority: 2,
            ModuleType: PracticeModuleType.Exercises,
            Title: $"Разминка: {warmupExercise.Title}",
            Description: warmupExercise.Description,
            TargetItemIds: [warmupExercise.Id]));

        // 2. Chord Review (SRS / Adaptive) — always present
        var chordSelection = _materialSelector.SelectChords(new AdaptiveSelectionRequest
        {
            TotalItems = 6,
            CatalogChords = catalogChords,
            ChordSkills = request.ChordSkills ?? [],
            ActiveSongChordIds = activeSongChords,
            UserSettings = request.UserSettings,
            NowUtc = now
        });

        var targetChordIds = chordSelection.Items.Select(i => i.Chord.Id).ToList();
        candidates.Add(new BlockCandidate(
            Weight: 0.25,
            Priority: 1,
            ModuleType: PracticeModuleType.Chords,
            Title: "Аккорды: интервальное повторение",
            Description: targetChordIds.Count > 0
                ? $"Повторение и закрепление аккордов: {string.Join(", ", targetChordIds)}"
                : "Изучение базовых аккордов",
            TargetItemIds: targetChordIds));

        // 3. Problem Transitions — included only when weak/due transitions or active song pairs exist; otherwise redistributed!
        var weakTransitions = SelectWeakTransitions(request.TransitionSkills ?? [], activeSongChords, activeSongs, now);
        if (weakTransitions.Count > 0)
        {
            var pairLabels = weakTransitions.Select(p => $"{p.From}->{p.To}").ToList();
            candidates.Add(new BlockCandidate(
                Weight: 0.25,
                Priority: 3,
                ModuleType: PracticeModuleType.Transitions,
                Title: "Проблемные переходы аккордов",
                Description: $"Отработка пар: {string.Join(", ", pairLabels.Select(p => p.Replace("->", " → ")))}",
                TargetItemIds: pairLabels));
        }

        // 4. Theory / Notes — included when uncompleted or due topics exist
        var theoryTargets = SelectTheoryTopics(request.TheorySkills ?? [], now);
        if (theoryTargets.Count > 0)
        {
            candidates.Add(new BlockCandidate(
                Weight: 0.15,
                Priority: 4,
                ModuleType: PracticeModuleType.Theory,
                Title: $"Ноты и теория: {theoryTargets[0].Title}",
                Description: theoryTargets[0].Description,
                TargetItemIds: theoryTargets.Select(t => t.Id).ToList()));
        }

        // 5. Song / SongSection Practice — included only when learner has active songs; otherwise redistributed!
        if (activeSongs.Count > 0)
        {
            var song = activeSongs[0];
            var targetSection = song.Sections
                .OrderBy(sec => sec.MasteryScore)
                .ThenBy(sec => sec.StartBar)
                .FirstOrDefault();

            var songTitle = targetSection is not null
                ? $"Песня «{song.Title}»: фрагмент «{targetSection.Name}»"
                : $"Практика песни «{song.Title}»";

            var songDesc = targetSection is not null
                ? $"Такты {targetSection.StartBar}–{targetSection.EndBar}, темп {targetSection.CurrentBpm}/{targetSection.TargetBpm} BPM"
                : $"Артист: {song.Artist}, темп {song.CurrentPracticeBpm}/{song.OriginalBpm} BPM";

            candidates.Add(new BlockCandidate(
                Weight: 0.20,
                Priority: 5,
                ModuleType: PracticeModuleType.Songs,
                Title: songTitle,
                Description: songDesc,
                TargetItemIds: song.ChordSymbols.ToList(),
                TargetSongId: song.Id,
                TargetSongSectionId: targetSection?.Id));
        }

        var allocatedBlocks = AllocateMinutesExact(candidates, request.TotalMinutes);

        return new PracticePlan
        {
            Id = Guid.NewGuid(),
            UserId = request.UserId,
            PlanDate = planDate,
            PlannedDurationMinutes = request.TotalMinutes,
            Status = PracticePlanStatus.Planned,
            Blocks = allocatedBlocks,
            CreatedAtUtc = now
        };
    }

    private static Exercise SelectWarmupExercise(
        IReadOnlyList<Exercise> exercises,
        IReadOnlyList<ExerciseProgress> progresses)
    {
        var progressById = progresses.ToDictionary(p => p.ExerciseId, StringComparer.OrdinalIgnoreCase);

        return exercises
            .OrderBy(e => e.Category is ExerciseCategory.FingerDexterity or ExerciseCategory.HandSynchronization ? 0 : 1)
            .ThenBy(e => progressById.TryGetValue(e.Id, out var p) && p.LastPracticedAtUtc.HasValue
                ? p.LastPracticedAtUtc.Value
                : DateTimeOffset.MinValue)
            .ThenBy(e => e.Difficulty)
            .First();
    }

    private static List<(string From, string To)> SelectWeakTransitions(
        IReadOnlyList<ChordTransitionSkill> transitionSkills,
        List<string> activeSongChords,
        IReadOnlyList<Song> activeSongs,
        DateTimeOffset now)
    {
        var activeSet = new HashSet<string>(activeSongChords, StringComparer.OrdinalIgnoreCase);

        var weakFromSkills = transitionSkills
            .Where(s => s.TotalAttempts > 0 &&
                (s.SuccessRate < 0.85 || s.MedianTransitionTimeMs > 900.0 || (s.NextReviewAtUtc.HasValue && s.NextReviewAtUtc.Value <= now)))
            .OrderByDescending(s =>
                (1.0 - s.SuccessRate) * 1000.0 +
                s.MedianTransitionTimeMs +
                ((activeSet.Contains(s.FromChordId) || activeSet.Contains(s.ToChordId)) ? 400.0 : 0.0))
            .Take(3)
            .Select(s => (s.FromChordId, s.ToChordId))
            .ToList();

        if (weakFromSkills.Count > 0)
        {
            return weakFromSkills;
        }

        // If user has active songs with chord sequences not yet practiced, extract pairs from the active songs
        const int MAX_PAIRS = 3;
        return activeSongs.SelectMany(song => song.ChordSymbols.Zip(song.ChordSymbols.Skip(1)))
            .Where(pair => !string.IsNullOrWhiteSpace(pair.First) && !string.IsNullOrWhiteSpace(pair.Second) &&
                !string.Equals(pair.First, pair.Second, StringComparison.OrdinalIgnoreCase))
            .Distinct()
            .Take(MAX_PAIRS)
            .ToList();
    }

    private static List<TheoryTopic> SelectTheoryTopics(
        IReadOnlyList<TheorySkill> theorySkills,
        DateTimeOffset now)
    {
        var skillMap = theorySkills.ToDictionary(s => s.TheoryTopicId, StringComparer.OrdinalIgnoreCase);

        return DefaultTheoryCatalog.All
            .Where(t =>
            {
                if (!skillMap.TryGetValue(t.Id, out var skill))
                {
                    return true;
                }

                if (skill.Status == TheoryTopicStatus.Skipped)
                {
                    return false;
                }

                if (skill.Status != TheoryTopicStatus.Completed)
                {
                    return true;
                }

                return skill.NextReviewAtUtc.HasValue && skill.NextReviewAtUtc.Value <= now;
            })
            .OrderBy(t => skillMap.TryGetValue(t.Id, out var s) && s.NextReviewAtUtc <= now ? 0 : 1)
            .ThenBy(t => t.StageOrder)
            .Take(2)
            .ToList();
    }

    private static List<PracticePlanBlock> AllocateMinutesExact(List<BlockCandidate> candidates, int totalMinutes)
    {
        var selected = totalMinutes < candidates.Count
            ? candidates.OrderBy(c => c.Priority).Take(totalMinutes).ToList()
            : candidates;

        var totalWeight = selected.Sum(c => c.Weight);
        var allocations = new int[selected.Count];

        if (totalMinutes <= selected.Count)
        {
            for (var i = 0; i < selected.Count; i++)
            {
                allocations[i] = 1;
            }
        }
        else
        {
            // Guarantee at least 1 minute per active block, then distribute remainder by Hamilton largest remainder
            var remaining = totalMinutes - selected.Count;
            var remainders = new (int Index, double Remainder)[selected.Count];

            for (var i = 0; i < selected.Count; i++)
            {
                allocations[i] = 1;
                var exactExtra = remaining * (selected[i].Weight / totalWeight);
                var wholeExtra = (int)Math.Floor(exactExtra);
                allocations[i] += wholeExtra;
                remainders[i] = (i, exactExtra - wholeExtra);
            }

            var distributed = allocations.Sum();
            var leftover = totalMinutes - distributed;
            foreach (var item in remainders.OrderByDescending(r => r.Remainder).ThenBy(r => r.Index))
            {
                if (leftover <= 0)
                {
                    break;
                }

                allocations[item.Index]++;
                leftover--;
            }
        }

        return selected
            .Select((c, idx) => new PracticePlanBlock
            {
                Id = Guid.NewGuid(),
                OrderIndex = idx + 1,
                ModuleType = c.ModuleType,
                Title = c.Title,
                Description = c.Description,
                DurationMinutes = allocations[idx],
                TargetItemIds = c.TargetItemIds,
                TargetSongId = c.TargetSongId,
                TargetSongSectionId = c.TargetSongSectionId
            })
            .ToList();
    }

    private sealed record BlockCandidate(
        double Weight,
        int Priority,
        PracticeModuleType ModuleType,
        string Title,
        string Description,
        List<string> TargetItemIds,
        Guid? TargetSongId = null,
        Guid? TargetSongSectionId = null);
}

/// <summary>
/// Builds a post-workout summary comparing current session performance against historical baselines (Spec 11, T4.1).
/// </summary>
public sealed class DailyWorkoutSummaryBuilder
{
    public DailyWorkoutSummary Build(
        PracticePlan plan,
        IReadOnlyList<PracticeAttempt> sessionAttempts,
        IReadOnlyList<PracticeAttempt> historicalAttempts,
        int activeDurationSeconds)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(sessionAttempts);
        ArgumentNullException.ThrowIfNull(historicalAttempts);

        var countable = sessionAttempts
            .Where(a => a.Outcome is AttemptOutcome.Correct or AttemptOutcome.Incorrect)
            .ToList();
        var correctCount = countable.Count(a => a.Outcome == AttemptOutcome.Correct);
        var accuracy = countable.Count > 0 ? (double)correctCount / countable.Count * 100.0 : 0.0;

        // Compare directed transitions (A -> B)
        var sessionTransitions = sessionAttempts
            .Where(a => a.ModuleType == PracticeModuleType.Transitions
                && a.Outcome == AttemptOutcome.Correct
                && !string.IsNullOrWhiteSpace(a.FromChordId)
                && !string.IsNullOrWhiteSpace(a.ToChordId)
                && a.TransitionTimeMs.HasValue)
            .GroupBy(a => (From: a.FromChordId!, To: a.ToChordId!), PairComparer.Instance);

        var transitionImprovements = new List<TransitionDeltaReport>();
        var highlights = new List<string>();

        foreach (var group in sessionTransitions)
        {
            var sessionMedian = Median(group.Select(g => (double)g.TransitionTimeMs!.Value));
            var sessionMaxBpm = group.Where(g => g.Bpm.HasValue).Select(g => g.Bpm!.Value).DefaultIfEmpty().Max();

            var histGroup = historicalAttempts
                .Where(a => a.ModuleType == PracticeModuleType.Transitions
                    && a.Outcome == AttemptOutcome.Correct
                    && string.Equals(a.FromChordId, group.Key.From, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(a.ToChordId, group.Key.To, StringComparison.OrdinalIgnoreCase)
                    && a.TransitionTimeMs.HasValue)
                .ToList();

            if (histGroup.Count > 0)
            {
                var histMedian = Median(histGroup.Select(g => (double)g.TransitionTimeMs!.Value));
                var deltaMs = sessionMedian - histMedian;
                var histMaxBpm = histGroup.Where(g => g.Bpm.HasValue).Select(g => g.Bpm!.Value).DefaultIfEmpty().Max();

                var headline = deltaMs < 0
                    ? $"Переход {group.Key.From} → {group.Key.To} ускорился на {Math.Abs(deltaMs):F0} мс"
                    : $"Переход {group.Key.From} → {group.Key.To}: медиана {sessionMedian:F0} мс";

                transitionImprovements.Add(new TransitionDeltaReport(
                    group.Key.From,
                    group.Key.To,
                    histMedian,
                    sessionMedian,
                    deltaMs,
                    histMaxBpm > 0 ? histMaxBpm : null,
                    sessionMaxBpm > 0 ? sessionMaxBpm : null,
                    headline));

                if (deltaMs < -10)
                {
                    highlights.Add(headline);
                }
            }
        }

        // Compare exercise working BPM growth
        var exerciseDeltas = new List<ExerciseTempoDeltaReport>();
        var sessionExercises = sessionAttempts
            .Where(a => a.ModuleType == PracticeModuleType.Exercises
                && a.Outcome == AttemptOutcome.Correct
                && !string.IsNullOrWhiteSpace(a.ExerciseId)
                && a.Bpm.HasValue)
            .GroupBy(a => a.ExerciseId!, StringComparer.OrdinalIgnoreCase);

        foreach (var exGroup in sessionExercises)
        {
            var sessionBpm = exGroup.Max(a => a.Bpm!.Value);
            var prevBpms = historicalAttempts
                .Where(a => a.ModuleType == PracticeModuleType.Exercises
                    && a.Outcome == AttemptOutcome.Correct
                    && string.Equals(a.ExerciseId, exGroup.Key, StringComparison.OrdinalIgnoreCase)
                    && a.Bpm.HasValue)
                .Select(a => a.Bpm!.Value)
                .ToList();

            if (prevBpms.Count > 0)
            {
                var prevMax = prevBpms.Max();
                var deltaBpm = sessionBpm - prevMax;
                exerciseDeltas.Add(new ExerciseTempoDeltaReport(exGroup.Key, prevMax, sessionBpm, deltaBpm));
                if (deltaBpm > 0)
                {
                    highlights.Add($"Рабочий темп упражнения {exGroup.Key} вырос с {prevMax} до {sessionBpm} BPM");
                }
            }
        }

        var completedCount = plan.Blocks.Count(b => b.IsCompleted);
        var skippedCount = plan.Blocks.Count(b => b.IsSkipped);
        int actualMinutes = (int)TimeSpan.FromSeconds(Math.Max(0, activeDurationSeconds)).TotalMinutes;

        return new DailyWorkoutSummary
        {
            PlanId = plan.Id,
            ActualDurationMinutes = actualMinutes,
            CompletedBlocksCount = completedCount,
            SkippedBlocksCount = skippedCount,
            TotalBlocksCount = plan.Blocks.Count,
            TotalAttempts = countable.Count,
            SuccessfulAttempts = correctCount,
            OverallAccuracyPercent = accuracy,
            TransitionImprovements = transitionImprovements,
            ExerciseTempoChanges = exerciseDeltas,
            Highlights = highlights
        };
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        if (sorted.Length == 0)
        {
            return 0.0;
        }

        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }

    private sealed class PairComparer : IEqualityComparer<(string From, string To)>
    {
        public static PairComparer Instance { get; } = new();

        public bool Equals((string From, string To) x, (string From, string To) y) =>
            string.Equals(x.From, y.From, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.To, y.To, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string From, string To) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.From),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.To));
    }
}
