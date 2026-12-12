using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Training;

public sealed class AnalyticsInput
{
    public Guid UserId { get; init; }
    public IReadOnlyList<PracticeSession> Sessions { get; init; } = [];
    public IReadOnlyList<PracticeAttempt> Attempts { get; init; } = [];
    public IReadOnlyList<ChordSkill> ChordSkills { get; init; } = [];
    public IReadOnlyList<ChordTransitionSkill> TransitionSkills { get; init; } = [];
    public IReadOnlyList<TheorySkill> TheorySkills { get; init; } = [];
    public IReadOnlyList<Song> Songs { get; init; } = [];
    public IReadOnlyList<SongProgress> SongProgresses { get; init; } = [];
    public IReadOnlyList<Chord>? ChordCatalog { get; init; }
    public DateTimeOffset? NowUtc { get; init; }
    public int PeriodDays { get; init; } = 30;
}

public sealed class OverallStatsSnapshot
{
    public int TotalPracticeSeconds { get; init; }
    public double TotalPracticeMinutes => TotalPracticeSeconds / 60.0;
    public int CompletedSessionsCount { get; init; }
    public int TotalAttempts { get; init; }
    public int AudioVerifiedAttempts { get; init; }
    public int ManualConfirmationAttempts { get; init; }
    public int InteractiveUiAttempts { get; init; }
    public double AudioVerifiedSuccessRatePercent { get; init; }
    public double ManualConfirmationSuccessRatePercent { get; init; }
    public int MasteredChordsCount { get; init; }
    public int TotalTrackedChordsCount { get; init; }
    public int CompletedTheoryTopicsCount { get; init; }
    public int TotalTheoryTopicsCount { get; init; }
    public int MasteredSongsCount { get; init; }
    public int CurrentPracticeStreakDays { get; init; }
    public int LongestPracticeStreakDays { get; init; }
    public IReadOnlyList<DateOnly> ActivePracticeDates { get; init; } = [];
}

public sealed class ChordAnalyticsRow
{
    public string ChordId { get; init; } = string.Empty;
    public string Symbol { get; init; } = string.Empty;
    public string RussianName { get; init; } = string.Empty;
    public double OverallMastery { get; init; }
    public double SymbolKnowledge { get; init; }
    public double RussianNameKnowledge { get; init; }
    public double ShapeRecognition { get; init; }
    public double ShapeRecall { get; init; }
    public double AudioExecution { get; init; }
    public int TotalAttempts { get; init; }
    public int CorrectAttempts { get; init; }
    public int AudioVerifiedAttempts { get; init; }
    public int AudioVerifiedCorrect { get; init; }
    public int ManualAttempts { get; init; }
    public int ManualCorrect { get; init; }
    public double AverageResponseTimeMs { get; init; }
    public DateTimeOffset? LastPracticedAtUtc { get; init; }
    public DateTimeOffset? NextReviewAtUtc { get; init; }
}

public sealed class TransitionAnalyticsRow
{
    public string FromChordId { get; init; } = string.Empty;
    public string ToChordId { get; init; } = string.Empty;
    public int TotalAttempts { get; init; }
    public double SuccessRatePercent { get; init; }
    public int AudioVerifiedAttempts { get; init; }
    public double AudioVerifiedMedianTimeMs { get; init; }
    public double AudioVerifiedSuccessRatePercent { get; init; }
    public int ManualAttempts { get; init; }
    public double ManualMedianTimeMs { get; init; }
    public double ManualSuccessRatePercent { get; init; }
    public double MedianTransitionTimeMs { get; init; }
    public double BestTransitionTimeMs { get; init; }
    public int MaxCleanBpm { get; init; }
    public double? PeriodSpeedDeltaMs { get; init; }
    public bool IsProblematic { get; init; }
}

public sealed class SongAnalyticsRow
{
    public Guid SongId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public SongLearningStatus Status { get; init; }
    public int CurrentTempoPercent { get; init; }
    public int BestTempoPercent { get; init; }
    public int TotalPracticeSeconds { get; init; }
    public int SectionCount { get; init; }
    public double AverageSectionMastery { get; init; }
}

public sealed record ChartSeriesPoint(DateOnly Date, double Value, int SampleCount);

public sealed record SkillRadarMetrics(
    double ChordMemory,
    double ChordAudioAccuracy,
    double TransitionSpeed,
    double TheoryAndStaff,
    double RhythmStability);

public sealed class AnalyticsChartsData
{
    public IReadOnlyList<ChartSeriesPoint> AudioVerifiedTransitionSpeedOverTime { get; init; } = [];
    public IReadOnlyList<ChartSeriesPoint> ManualTransitionSpeedOverTime { get; init; } = [];
    public IReadOnlyList<ChartSeriesPoint> AudioVerifiedSuccessRateOverTime { get; init; } = [];
    public IReadOnlyList<ChartSeriesPoint> ManualSuccessRateOverTime { get; init; } = [];
    public IReadOnlyList<ChartSeriesPoint> WorkingBpmOverTime { get; init; } = [];
    public IReadOnlyList<ChartSeriesPoint> DailyPracticeMinutes { get; init; } = [];
    public IReadOnlyList<ChartSeriesPoint> NewChordsLearnedOverTime { get; init; } = [];
    public required SkillRadarMetrics SkillRadar { get; init; }
}

public sealed class AnalyticsDashboardReport
{
    public required OverallStatsSnapshot Summary { get; init; }
    public IReadOnlyList<ChordAnalyticsRow> Chords { get; init; } = [];
    public IReadOnlyList<TransitionAnalyticsRow> Transitions { get; init; } = [];
    public IReadOnlyList<TransitionAnalyticsRow> TopProblematicTransitions { get; init; } = [];
    public IReadOnlyList<SongAnalyticsRow> Songs { get; init; } = [];
    public required AnalyticsChartsData Charts { get; init; }
}

/// <summary>
/// Computes progress analytics, directed transition matrices (A->B vs B->A),
/// and time-series SVG chart payloads with strict separation between
/// <see cref="VerificationMethod.AudioVerified"/> and <see cref="VerificationMethod.ManualConfirmation"/> (Spec 12.1-12.5, T4.2).
/// </summary>
public sealed class AnalyticsService
{
    public AnalyticsDashboardReport BuildReport(AnalyticsInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var now = input.NowUtc ?? DateTimeOffset.UtcNow;
        var periodDays = Math.Max(2, input.PeriodDays);
        var catalog = (input.ChordCatalog is { Count: > 0 } ? input.ChordCatalog : DefaultChordCatalog.All)
            .ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        // Exclude LowConfidence / NoSignal / Skipped from outcome accuracy ratios
        var evaluatedAttempts = input.Attempts
            .Where(a => a.Outcome is AttemptOutcome.Correct or AttemptOutcome.Incorrect)
            .ToList();

        var audioAttempts = evaluatedAttempts
            .Where(a => a.VerificationMethod == VerificationMethod.AudioVerified)
            .ToList();
        var manualAttempts = evaluatedAttempts
            .Where(a => a.VerificationMethod == VerificationMethod.ManualConfirmation)
            .ToList();
        var uiAttempts = evaluatedAttempts
            .Where(a => a.VerificationMethod == VerificationMethod.InteractiveUi)
            .ToList();

        var activeDates = CollectActiveDates(input.Sessions, input.Attempts);
        var (currentStreak, longestStreak) = ComputeStreaks(activeDates, DateOnly.FromDateTime(now.LocalDateTime));

        var totalSeconds = input.Sessions.Sum(s => Math.Max(0, s.ActiveDurationSeconds));
        var masteredChords = input.ChordSkills.Count(s => s.OverallMastery >= 0.75 || s.RepetitionStage >= 3);
        var completedTheory = input.TheorySkills.Count(s => s.Status == TheoryTopicStatus.Completed);
        var masteredSongs = BuildSongRows(input.Songs, input.SongProgresses).Count(s => s.Status == SongLearningStatus.Mastered);

        var summary = new OverallStatsSnapshot
        {
            TotalPracticeSeconds = totalSeconds,
            CompletedSessionsCount = input.Sessions.Count,
            TotalAttempts = evaluatedAttempts.Count,
            AudioVerifiedAttempts = audioAttempts.Count,
            ManualConfirmationAttempts = manualAttempts.Count,
            InteractiveUiAttempts = uiAttempts.Count,
            AudioVerifiedSuccessRatePercent = SuccessRatePercent(audioAttempts),
            ManualConfirmationSuccessRatePercent = SuccessRatePercent(manualAttempts),
            MasteredChordsCount = masteredChords,
            TotalTrackedChordsCount = input.ChordSkills.Count,
            CompletedTheoryTopicsCount = completedTheory,
            TotalTheoryTopicsCount = DefaultTheoryCatalog.All.Count,
            MasteredSongsCount = masteredSongs,
            CurrentPracticeStreakDays = currentStreak,
            LongestPracticeStreakDays = longestStreak,
            ActivePracticeDates = activeDates
        };

        var chordRows = BuildChordRows(input.ChordSkills, evaluatedAttempts, catalog);
        var transitionRows = BuildDirectedTransitionRows(input.TransitionSkills, evaluatedAttempts, now, periodDays);
        var worstTransitions = transitionRows
            .Where(t => t.TotalAttempts > 0)
            .OrderByDescending(t => t.IsProblematic ? 1 : 0)
            .ThenByDescending(t => (100.0 - t.SuccessRatePercent) * 20.0 + t.MedianTransitionTimeMs)
            .Take(10)
            .ToList();

        var songRows = BuildSongRows(input.Songs, input.SongProgresses);
        var charts = BuildCharts(input, evaluatedAttempts, audioAttempts, manualAttempts, chordRows, transitionRows, now, periodDays);

        return new AnalyticsDashboardReport
        {
            Summary = summary,
            Chords = chordRows,
            Transitions = transitionRows,
            TopProblematicTransitions = worstTransitions,
            Songs = songRows,
            Charts = charts
        };
    }

    private static List<ChordAnalyticsRow> BuildChordRows(
        IReadOnlyList<ChordSkill> chordSkills,
        IReadOnlyList<PracticeAttempt> evaluatedAttempts,
        Dictionary<string, Chord> catalog)
    {
        var attemptsByChord = evaluatedAttempts
            .Where(a => !string.IsNullOrWhiteSpace(a.TargetChordId) && a.ModuleType == PracticeModuleType.Chords)
            .GroupBy(a => a.TargetChordId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var rows = new List<ChordAnalyticsRow>(chordSkills.Count);
        foreach (var skill in chordSkills)
        {
            catalog.TryGetValue(skill.ChordId, out var chord);
            attemptsByChord.TryGetValue(skill.ChordId, out var chordAttempts);
            chordAttempts ??= [];

            var audio = chordAttempts.Where(a => a.VerificationMethod == VerificationMethod.AudioVerified).ToList();
            var manual = chordAttempts.Where(a => a.VerificationMethod == VerificationMethod.ManualConfirmation).ToList();

            rows.Add(new ChordAnalyticsRow
            {
                ChordId = skill.ChordId,
                Symbol = chord?.Symbol ?? skill.ChordId,
                RussianName = chord?.RussianName ?? skill.ChordId,
                OverallMastery = skill.OverallMastery,
                SymbolKnowledge = skill.SymbolKnowledge,
                RussianNameKnowledge = skill.RussianNameKnowledge,
                ShapeRecognition = skill.ShapeRecognition,
                ShapeRecall = skill.ShapeRecall,
                AudioExecution = skill.AudioExecution,
                TotalAttempts = skill.TotalAttempts,
                CorrectAttempts = skill.CorrectAttempts,
                AudioVerifiedAttempts = audio.Count,
                AudioVerifiedCorrect = audio.Count(a => a.Outcome == AttemptOutcome.Correct),
                ManualAttempts = manual.Count,
                ManualCorrect = manual.Count(a => a.Outcome == AttemptOutcome.Correct),
                AverageResponseTimeMs = skill.AverageResponseTimeMs,
                LastPracticedAtUtc = skill.LastPracticedAtUtc,
                NextReviewAtUtc = skill.NextReviewAtUtc
            });
        }

        return rows.OrderByDescending(r => r.OverallMastery).ThenBy(r => r.Symbol).ToList();
    }

    private static List<TransitionAnalyticsRow> BuildDirectedTransitionRows(
        IReadOnlyList<ChordTransitionSkill> transitionSkills,
        IReadOnlyList<PracticeAttempt> evaluatedAttempts,
        DateTimeOffset now,
        int periodDays)
    {
        var attemptsByPair = evaluatedAttempts
            .Where(a => a.ModuleType == PracticeModuleType.Transitions
                && !string.IsNullOrWhiteSpace(a.FromChordId)
                && !string.IsNullOrWhiteSpace(a.ToChordId))
            .GroupBy(a => (a.FromChordId!.ToUpperInvariant(), a.ToChordId!.ToUpperInvariant()))
            .ToDictionary(g => g.Key, g => g.ToList());

        var skillMap = transitionSkills
            .GroupBy(s => (s.FromChordId.ToUpperInvariant(), s.ToChordId.ToUpperInvariant()))
            .ToDictionary(g => g.Key, g => g.First());

        var allKeys = skillMap.Keys.Union(attemptsByPair.Keys).ToList();
        var windowStart = now.AddDays(-periodDays);
        var midPoint = now.AddDays(-periodDays / 2.0);
        var rows = new List<TransitionAnalyticsRow>(allKeys.Count);

        foreach (var key in allKeys)
        {
            skillMap.TryGetValue(key, out var skill);
            attemptsByPair.TryGetValue(key, out var pairAttempts);
            pairAttempts ??= [];

            var fromId = skill?.FromChordId ?? pairAttempts[0].FromChordId!;
            var toId = skill?.ToChordId ?? pairAttempts[0].ToChordId!;

            var audio = pairAttempts.Where(a => a.VerificationMethod == VerificationMethod.AudioVerified).ToList();
            var manual = pairAttempts.Where(a => a.VerificationMethod == VerificationMethod.ManualConfirmation).ToList();

            var allTimes = pairAttempts
                .Where(a => a.Outcome == AttemptOutcome.Correct && a.TransitionTimeMs.HasValue)
                .Select(a => (double)a.TransitionTimeMs!.Value)
                .ToList();

            var audioTimes = audio
                .Where(a => a.Outcome == AttemptOutcome.Correct && a.TransitionTimeMs.HasValue)
                .Select(a => (double)a.TransitionTimeMs!.Value)
                .ToList();

            var manualTimes = manual
                .Where(a => a.Outcome == AttemptOutcome.Correct && a.TransitionTimeMs.HasValue)
                .Select(a => (double)a.TransitionTimeMs!.Value)
                .ToList();

            var totalCount = pairAttempts.Count > 0 ? pairAttempts.Count : (skill?.TotalAttempts ?? 0);
            var successRate = pairAttempts.Count > 0
                ? SuccessRatePercent(pairAttempts)
                : (skill?.SuccessRate ?? 0.0) * 100.0;

            var medianTime = allTimes.Count > 0
                ? Median(allTimes)
                : (skill?.MedianTransitionTimeMs ?? 0.0);

            var bestTime = allTimes.Count > 0
                ? allTimes.Min()
                : (skill?.BestTransitionTimeMs ?? 0.0);

            var maxBpm = pairAttempts.Where(a => a.Outcome == AttemptOutcome.Correct && a.Bpm.HasValue)
                .Select(a => a.Bpm!.Value)
                .DefaultIfEmpty(skill?.MaxCleanBpm ?? 0)
                .Max();

            // Period speed delta: keep AudioVerified isolated from ManualConfirmation when audio samples exist
            var deltaSource = audioTimes.Count > 0 ? audio : pairAttempts;
            double? speedDelta = null;
            var earlierTimes = deltaSource
                .Where(a => a.Outcome == AttemptOutcome.Correct && a.TransitionTimeMs.HasValue
                    && a.CreatedAtUtc >= windowStart && a.CreatedAtUtc < midPoint)
                .Select(a => (double)a.TransitionTimeMs!.Value)
                .ToList();
            var recentTimes = deltaSource
                .Where(a => a.Outcome == AttemptOutcome.Correct && a.TransitionTimeMs.HasValue
                    && a.CreatedAtUtc >= midPoint && a.CreatedAtUtc <= now)
                .Select(a => (double)a.TransitionTimeMs!.Value)
                .ToList();

            if (earlierTimes.Count > 0 && recentTimes.Count > 0)
            {
                speedDelta = Median(recentTimes) - Median(earlierTimes);
            }

            var isProblematic = totalCount > 0 && (medianTime > 1100.0 || successRate < 75.0);

            rows.Add(new TransitionAnalyticsRow
            {
                FromChordId = fromId,
                ToChordId = toId,
                TotalAttempts = totalCount,
                SuccessRatePercent = successRate,
                AudioVerifiedAttempts = audio.Count,
                AudioVerifiedMedianTimeMs = Median(audioTimes),
                AudioVerifiedSuccessRatePercent = SuccessRatePercent(audio),
                ManualAttempts = manual.Count,
                ManualMedianTimeMs = Median(manualTimes),
                ManualSuccessRatePercent = SuccessRatePercent(manual),
                MedianTransitionTimeMs = medianTime,
                BestTransitionTimeMs = bestTime,
                MaxCleanBpm = maxBpm,
                PeriodSpeedDeltaMs = speedDelta,
                IsProblematic = isProblematic
            });
        }

        return rows.OrderBy(r => r.FromChordId).ThenBy(r => r.ToChordId).ToList();
    }

    private static List<SongAnalyticsRow> BuildSongRows(
        IReadOnlyList<Song> songs,
        IReadOnlyList<SongProgress> progresses)
    {
        var progressBySong = progresses.ToDictionary(p => p.SongId);

        return songs.Select(song =>
        {
            progressBySong.TryGetValue(song.Id, out var prog);
            var avgSection = song.Sections.Count > 0
                ? song.Sections.Average(sec => sec.MasteryScore)
                : 0.0;

            return new SongAnalyticsRow
            {
                SongId = song.Id,
                Title = song.Title,
                Artist = song.Artist,
                Status = prog?.Status ?? song.Status,
                CurrentTempoPercent = prog?.CurrentTempoPercent ?? 100,
                BestTempoPercent = prog?.BestTempoPercent ?? 0,
                TotalPracticeSeconds = prog?.TotalPracticeSeconds ?? 0,
                SectionCount = song.Sections.Count,
                AverageSectionMastery = avgSection
            };
        }).ToList();
    }

    private static AnalyticsChartsData BuildCharts(
        AnalyticsInput input,
        IReadOnlyList<PracticeAttempt> evaluatedAttempts,
        IReadOnlyList<PracticeAttempt> audioAttempts,
        IReadOnlyList<PracticeAttempt> manualAttempts,
        IReadOnlyList<ChordAnalyticsRow> chordRows,
        IReadOnlyList<TransitionAnalyticsRow> transitionRows,
        DateTimeOffset now,
        int periodDays)
    {
        var startDate = DateOnly.FromDateTime(now.AddDays(-(periodDays - 1)).LocalDateTime);

        var audioTransitionSpeed = audioAttempts
            .Where(a => a.ModuleType == PracticeModuleType.Transitions
                && a.Outcome == AttemptOutcome.Correct
                && a.TransitionTimeMs.HasValue
                && DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime) >= startDate)
            .GroupBy(a => DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new ChartSeriesPoint(
                g.Key,
                Median(g.Select(x => (double)x.TransitionTimeMs!.Value)),
                g.Count()))
            .ToList();

        var manualTransitionSpeed = manualAttempts
            .Where(a => a.ModuleType == PracticeModuleType.Transitions
                && a.Outcome == AttemptOutcome.Correct
                && a.TransitionTimeMs.HasValue
                && DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime) >= startDate)
            .GroupBy(a => DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new ChartSeriesPoint(
                g.Key,
                Median(g.Select(x => (double)x.TransitionTimeMs!.Value)),
                g.Count()))
            .ToList();

        var audioSuccessSeries = audioAttempts
            .Where(a => DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime) >= startDate)
            .GroupBy(a => DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new ChartSeriesPoint(g.Key, SuccessRatePercent(g.ToList()), g.Count()))
            .ToList();

        var manualSuccessSeries = manualAttempts
            .Where(a => DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime) >= startDate)
            .GroupBy(a => DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new ChartSeriesPoint(g.Key, SuccessRatePercent(g.ToList()), g.Count()))
            .ToList();

        var bpmSeries = evaluatedAttempts
            .Where(a => a.Outcome == AttemptOutcome.Correct && a.Bpm.HasValue
                && DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime) >= startDate)
            .GroupBy(a => DateOnly.FromDateTime(a.CreatedAtUtc.LocalDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new ChartSeriesPoint(g.Key, g.Max(x => x.Bpm!.Value), g.Count()))
            .ToList();

        var dailyMinutes = input.Sessions
            .Where(s => DateOnly.FromDateTime(s.StartedAtUtc.LocalDateTime) >= startDate)
            .GroupBy(s => DateOnly.FromDateTime(s.StartedAtUtc.LocalDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new ChartSeriesPoint(
                g.Key,
                g.Sum(s => s.ActiveDurationSeconds) / 60.0,
                g.Count()))
            .ToList();

        var learnedChordsOverTime = input.ChordSkills
            .Where(s => s.MasteredAtUtc.HasValue && DateOnly.FromDateTime(s.MasteredAtUtc.Value.LocalDateTime) >= startDate)
            .GroupBy(s => DateOnly.FromDateTime(s.MasteredAtUtc!.Value.LocalDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new ChartSeriesPoint(g.Key, g.Count(), g.Count()))
            .ToList();

        // Radar metrics 0..100
        var chordMemory = chordRows.Count > 0
            ? chordRows.Average(c => (c.SymbolKnowledge + c.RussianNameKnowledge + c.ShapeRecognition + c.ShapeRecall) / 4.0) * 100.0
            : 0.0;

        var chordAudio = chordRows.Count > 0
            ? chordRows.Average(c => c.AudioExecution) * 100.0
            : 0.0;

        var transitionSpeedScore = transitionRows.Any(t => t.MedianTransitionTimeMs > 0)
            ? Math.Clamp(
                transitionRows
                    .Where(t => t.MedianTransitionTimeMs > 0)
                    .Average(t => Math.Clamp(600.0 / t.MedianTransitionTimeMs, 0.0, 1.0)) * 100.0,
                0.0,
                100.0)
            : 0.0;

        var theoryScore = input.TheorySkills.Count > 0
            ? input.TheorySkills.Average(t => t.MasteryScore) * 100.0
            : 0.0;

        var rhythmAttempts = evaluatedAttempts.Where(a => a.RhythmOffsetMs.HasValue).ToList();
        var rhythmStability = rhythmAttempts.Count > 0
            ? Math.Clamp(100.0 - rhythmAttempts.Average(a => Math.Abs(a.RhythmOffsetMs!.Value)) * 0.5, 0.0, 100.0)
            : 0.0;

        return new AnalyticsChartsData
        {
            AudioVerifiedTransitionSpeedOverTime = audioTransitionSpeed,
            ManualTransitionSpeedOverTime = manualTransitionSpeed,
            AudioVerifiedSuccessRateOverTime = audioSuccessSeries,
            ManualSuccessRateOverTime = manualSuccessSeries,
            WorkingBpmOverTime = bpmSeries,
            DailyPracticeMinutes = dailyMinutes,
            NewChordsLearnedOverTime = learnedChordsOverTime,
            SkillRadar = new SkillRadarMetrics(
                ChordMemory: Math.Round(chordMemory, 1),
                ChordAudioAccuracy: Math.Round(chordAudio, 1),
                TransitionSpeed: Math.Round(transitionSpeedScore, 1),
                TheoryAndStaff: Math.Round(theoryScore, 1),
                RhythmStability: Math.Round(rhythmStability, 1))
        };
    }

    private static List<DateOnly> CollectActiveDates(
        IReadOnlyList<PracticeSession> sessions,
        IReadOnlyList<PracticeAttempt> attempts)
    {
        var dates = new HashSet<DateOnly>();
        foreach (var session in sessions)
        {
            dates.Add(DateOnly.FromDateTime(session.StartedAtUtc.LocalDateTime));
        }

        foreach (var attempt in attempts)
        {
            dates.Add(DateOnly.FromDateTime(attempt.CreatedAtUtc.LocalDateTime));
        }

        return dates.OrderBy(d => d).ToList();
    }

    private static (int CurrentStreak, int LongestStreak) ComputeStreaks(
        IReadOnlyList<DateOnly> sortedDates,
        DateOnly today)
    {
        if (sortedDates.Count == 0)
        {
            return (0, 0);
        }

        var longest = 1;
        var run = 1;
        for (var i = 1; i < sortedDates.Count; i++)
        {
            if (sortedDates[i].DayNumber - sortedDates[i - 1].DayNumber == 1)
            {
                run++;
                longest = Math.Max(longest, run);
            }
            else
            {
                run = 1;
            }
        }

        // Current streak counts back from today (or yesterday if user hasn't practiced yet today)
        var dateSet = sortedDates.ToHashSet();
        var cursor = dateSet.Contains(today)
            ? today
            : dateSet.Contains(today.AddDays(-1))
                ? today.AddDays(-1)
                : (DateOnly?)null;

        var current = 0;
        while (cursor.HasValue && dateSet.Contains(cursor.Value))
        {
            current++;
            cursor = cursor.Value.AddDays(-1);
        }

        return (current, longest);
    }

    private static double SuccessRatePercent(IReadOnlyList<PracticeAttempt> attempts)
    {
        if (attempts.Count == 0)
        {
            return 0.0;
        }

        var ok = attempts.Count(a => a.Outcome == AttemptOutcome.Correct);
        return (double)ok / attempts.Count * 100.0;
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
}
