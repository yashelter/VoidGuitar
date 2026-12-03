using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Training;

public sealed class AdaptiveSelectionRequest
{
    public int TotalItems { get; init; } = 10;
    public IReadOnlyList<Chord>? CatalogChords { get; init; }
    public IReadOnlyList<ChordSkill>? ChordSkills { get; init; }
    public IReadOnlyCollection<string>? ActiveSongChordIds { get; init; }
    public UserSettings? UserSettings { get; init; }
    public DateTimeOffset? NowUtc { get; init; }
}

public sealed record AdaptiveSelectedChord(
    Chord Chord,
    AdaptiveBucket Bucket,
    double PriorityScore,
    bool IsFromActiveSong,
    string Reason);

public sealed class AdaptiveSelectionResult
{
    public IReadOnlyList<AdaptiveSelectedChord> Items { get; init; } = [];
    public int StrugglingOrDueCount { get; init; }
    public int NewMaterialCount { get; init; }
    public int ConsolidationCount { get; init; }
    public bool AdaptiveModeUsed { get; init; }
}

public sealed record AdaptiveSelectedTransition(
    string FromChordId,
    string ToChordId,
    AdaptiveBucket Bucket,
    double PriorityScore,
    bool IsFromActiveSong);

/// <summary>
/// Selects adaptive study queues using the 60% struggling/due, 25% new material,
/// and 15% consolidation quota split with automatic quota redistribution and user overrides (Spec 10.4, 10.6).
/// </summary>
public sealed class AdaptiveMaterialSelector
{
    public const double StrugglingDueQuota = 0.60;
    public const double NewMaterialQuota = 0.25;
    public const double ConsolidationQuota = 0.15;

    public AdaptiveSelectionResult SelectChords(AdaptiveSelectionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = request.NowUtc ?? DateTimeOffset.UtcNow;
        var catalog = request.CatalogChords is { Count: > 0 }
            ? request.CatalogChords
            : DefaultChordCatalog.All;

        var skillsByChordId = (request.ChordSkills ?? [])
            .ToDictionary(s => s.ChordId, StringComparer.OrdinalIgnoreCase);

        var excludedIds = new HashSet<string>(
            request.UserSettings?.ExcludedChordIds ?? [],
            StringComparer.OrdinalIgnoreCase);

        var prioritizedIds = new HashSet<string>(
            request.UserSettings?.PrioritizedChordIds ?? [],
            StringComparer.OrdinalIgnoreCase);

        var activeSongIds = new HashSet<string>(
            request.ActiveSongChordIds ?? [],
            StringComparer.OrdinalIgnoreCase);

        var eligible = catalog
            .Where(c => !excludedIds.Contains(c.Id))
            .Where(c => !skillsByChordId.TryGetValue(c.Id, out var skill) || !skill.IsExcluded)
            .ToList();

        var totalWanted = Math.Min(Math.Max(0, request.TotalItems), eligible.Count);
        if (totalWanted == 0)
        {
            return new AdaptiveSelectionResult
            {
                AdaptiveModeUsed = request.UserSettings?.AdaptiveModeEnabled ?? true
            };
        }

        // Spec 10.6: When adaptive mode is disabled, return manual/catalog order while keeping exclusions & manual priorities
        if (request.UserSettings is { AdaptiveModeEnabled: false })
        {
            var sequential = eligible
                .OrderByDescending(c => prioritizedIds.Contains(c.Id) ? 1 : 0)
                .ThenByDescending(c => skillsByChordId.TryGetValue(c.Id, out var sk) ? sk.ManualPriority : 0)
                .ThenBy(c => c.SortOrder)
                .Take(totalWanted)
                .Select(c => new AdaptiveSelectedChord(
                    c,
                    AdaptiveBucket.NewMaterial,
                    PriorityScore: 1.0,
                    IsFromActiveSong: activeSongIds.Contains(c.Id),
                    Reason: "Ручной порядок (адаптивный режим отключён)"))
                .ToList();

            return new AdaptiveSelectionResult
            {
                Items = sequential,
                NewMaterialCount = sequential.Count,
                AdaptiveModeUsed = false
            };
        }

        // Classify eligible chords into the 3 quota buckets
        var strugglingPool = new List<AdaptiveSelectedChord>();
        var newPool = new List<AdaptiveSelectedChord>();
        var consolidationPool = new List<AdaptiveSelectedChord>();

        foreach (var chord in eligible)
        {
            skillsByChordId.TryGetValue(chord.Id, out var skill);
            var isSongChord = activeSongIds.Contains(chord.Id);
            var manualBoost = (prioritizedIds.Contains(chord.Id) ? 5.0 : 0.0)
                + (skill?.ManualPriority ?? 0) * 2.0;

            if (skill is null || skill.TotalAttempts == 0)
            {
                var score = (isSongChord ? 10.0 : 0.0) + manualBoost + (6.0 - chord.Difficulty);
                newPool.Add(new AdaptiveSelectedChord(
                    chord,
                    AdaptiveBucket.NewMaterial,
                    score,
                    isSongChord,
                    isSongChord ? "Новый аккорд из изучаемой песни" : "Новый аккорд"));
                continue;
            }

            var isDue = skill.NextReviewAtUtc.HasValue && skill.NextReviewAtUtc.Value <= now;
            var accuracy = skill.TotalAttempts > 0 ? (double)skill.CorrectAttempts / skill.TotalAttempts : 1.0;
            var isWeak = skill.OverallMastery < 0.70 || accuracy < 0.75 || skill.RepetitionStage == 0;

            if (isDue || isWeak)
            {
                var overdueDays = skill.NextReviewAtUtc.HasValue && skill.NextReviewAtUtc.Value < now
                    ? Math.Min(30.0, (now - skill.NextReviewAtUtc.Value).TotalDays)
                    : 0.0;
                var score = (isDue ? 6.0 : 0.0)
                    + (1.0 - skill.OverallMastery) * 5.0
                    + (1.0 - accuracy) * 4.0
                    + overdueDays * 0.25
                    + (isSongChord ? 3.0 : 0.0)
                    + manualBoost;

                strugglingPool.Add(new AdaptiveSelectedChord(
                    chord,
                    AdaptiveBucket.StrugglingOrDue,
                    score,
                    isSongChord,
                    isDue ? "Плановое повторение (SRS)" : "Проблемный аккорд"));
            }
            else
            {
                var daysSince = skill.LastPracticedAtUtc.HasValue
                    ? Math.Min(30.0, (now - skill.LastPracticedAtUtc.Value).TotalDays)
                    : 0.0;
                var score = daysSince * 0.3 + (1.0 - skill.OverallMastery) + (isSongChord ? 1.5 : 0.0) + manualBoost;

                consolidationPool.Add(new AdaptiveSelectedChord(
                    chord,
                    AdaptiveBucket.Consolidation,
                    score,
                    isSongChord,
                    "Закрепление изученного"));
            }
        }

        strugglingPool = strugglingPool.OrderByDescending(x => x.PriorityScore).ThenBy(x => x.Chord.SortOrder).ToList();
        newPool = newPool.OrderByDescending(x => x.PriorityScore).ThenBy(x => x.Chord.SortOrder).ToList();
        consolidationPool = consolidationPool.OrderByDescending(x => x.PriorityScore).ThenBy(x => x.Chord.SortOrder).ToList();

        // Compute base 60 / 25 / 15 targets
        var strugglingTarget = (int)Math.Round(totalWanted * StrugglingDueQuota, MidpointRounding.AwayFromZero);
        var newTarget = (int)Math.Round(totalWanted * NewMaterialQuota, MidpointRounding.AwayFromZero);
        var consolidationTarget = Math.Max(0, totalWanted - strugglingTarget - newTarget);

        // First pass: take up to target from each bucket
        var takenStruggling = strugglingPool.Take(strugglingTarget).ToList();
        var takenNew = newPool.Take(newTarget).ToList();
        var takenConsolidation = consolidationPool.Take(consolidationTarget).ToList();

        var selected = new List<AdaptiveSelectedChord>(totalWanted);
        selected.AddRange(takenStruggling);
        selected.AddRange(takenNew);
        selected.AddRange(takenConsolidation);

        // Second pass: redistribute unfilled quota across remaining candidates (priority: Struggling/Due -> New -> Consolidation)
        var remainingNeeded = totalWanted - selected.Count;
        if (remainingNeeded > 0)
        {
            var overflow = strugglingPool.Skip(takenStruggling.Count)
                .Concat(newPool.Skip(takenNew.Count))
                .Concat(consolidationPool.Skip(takenConsolidation.Count))
                .Take(remainingNeeded)
                .ToList();

            selected.AddRange(overflow);
        }

        return new AdaptiveSelectionResult
        {
            Items = selected,
            StrugglingOrDueCount = selected.Count(i => i.Bucket == AdaptiveBucket.StrugglingOrDue),
            NewMaterialCount = selected.Count(i => i.Bucket == AdaptiveBucket.NewMaterial),
            ConsolidationCount = selected.Count(i => i.Bucket == AdaptiveBucket.Consolidation),
            AdaptiveModeUsed = true
        };
    }

    /// <summary>
    /// Selects directed chord transitions using the same 60/25/15 priority rules,
    /// keeping A -> B and B -> A distinct.
    /// </summary>
    public IReadOnlyList<AdaptiveSelectedTransition> SelectTransitions(
        int totalPairs,
        IReadOnlyList<ChordTransitionSkill> transitionSkills,
        IReadOnlyCollection<string>? activeSongChordIds = null,
        UserSettings? userSettings = null,
        DateTimeOffset? nowUtc = null)
    {
        if (totalPairs <= 0)
        {
            return [];
        }

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var excluded = new HashSet<string>(userSettings?.ExcludedChordIds ?? [], StringComparer.OrdinalIgnoreCase);
        var activeSongs = new HashSet<string>(activeSongChordIds ?? [], StringComparer.OrdinalIgnoreCase);

        var eligible = transitionSkills
            .Where(s => !excluded.Contains(s.FromChordId) && !excluded.Contains(s.ToChordId))
            .ToList();

        var struggling = new List<AdaptiveSelectedTransition>();
        var consolidation = new List<AdaptiveSelectedTransition>();

        foreach (var pair in eligible)
        {
            var isSong = activeSongs.Contains(pair.FromChordId) || activeSongs.Contains(pair.ToChordId);
            var isDue = pair.NextReviewAtUtc.HasValue && pair.NextReviewAtUtc.Value <= now;
            var isWeak = pair.SuccessRate < 0.80 || pair.MedianTransitionTimeMs > 1200.0;

            if (isDue || isWeak)
            {
                var score = (isDue ? 500.0 : 0.0)
                    + (1.0 - pair.SuccessRate) * 1000.0
                    + pair.MedianTransitionTimeMs
                    + (isSong ? 400.0 : 0.0);
                struggling.Add(new AdaptiveSelectedTransition(
                    pair.FromChordId,
                    pair.ToChordId,
                    AdaptiveBucket.StrugglingOrDue,
                    score,
                    isSong));
            }
            else
            {
                var score = pair.MedianTransitionTimeMs * 0.5 + (isSong ? 200.0 : 0.0);
                consolidation.Add(new AdaptiveSelectedTransition(
                    pair.FromChordId,
                    pair.ToChordId,
                    AdaptiveBucket.Consolidation,
                    score,
                    isSong));
            }
        }

        var strugglingLimit = (int)Math.Round(totalPairs * StrugglingDueQuota, MidpointRounding.AwayFromZero);
        var orderedStruggling = struggling.OrderByDescending(x => x.PriorityScore).ToList();
        var orderedConsolidation = consolidation.OrderByDescending(x => x.PriorityScore).ToList();

        var result = orderedStruggling.Take(strugglingLimit).ToList();
        var consolidationTake = Math.Max(0, totalPairs - result.Count);
        result.AddRange(orderedConsolidation.Take(consolidationTake));

        if (result.Count < totalPairs)
        {
            result.AddRange(orderedStruggling.Skip(strugglingLimit).Take(totalPairs - result.Count));
        }

        return result;
    }
}
