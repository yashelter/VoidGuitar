using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Tablature;

namespace VoidGuitar.Core.Training;

public enum SongRecommendationKind
{
    UnlearnedChord = 0,
    WeakChord = 1,
    SlowOrWeakTransition = 2
}

public sealed record SongSkillRecommendation(
    SongRecommendationKind Kind,
    int PriorityRank,
    double SeverityScore,
    string Title,
    string Reason,
    PracticeModuleType RecommendedModule,
    string DeepLinkRoute,
    string? TargetChordId = null,
    string? FromChordId = null,
    string? ToChordId = null);

public sealed class SongSkillAnalysisResult
{
    public Guid SongId { get; init; }
    public string SongTitle { get; init; } = string.Empty;
    public IReadOnlyList<string> UniqueChordIds { get; init; } = [];
    public IReadOnlyList<(string FromChordId, string ToChordId)> DetectedTransitionPairs { get; init; } = [];
    public double ReadinessScore { get; init; }
    public bool IsReadyToPlayAtTargetTempo { get; init; }
    public IReadOnlyList<SongSkillRecommendation> Recommendations { get; init; } = [];
    public string SummaryMessage { get; init; } = string.Empty;
}

/// <summary>
/// Analyzes a song or song section against the learner's chord and transition skills
/// to identify unlearned chords and slow/error-prone directed transitions (Spec 7.8, T3.3).
/// </summary>
public sealed class SongSkillAnalyzer
{
    public double WeakChordMasteryThreshold { get; init; } = 0.65;
    public double SlowTransitionMsThreshold { get; init; } = 1100.0;
    public double WeakTransitionSuccessThreshold { get; init; } = 0.75;

    public SongSkillAnalysisResult AnalyzeSong(
        Song song,
        IEnumerable<ChordSkill> chordSkills,
        IEnumerable<ChordTransitionSkill> transitionSkills,
        TablatureMetadata? tablatureMetadata = null,
        IReadOnlyList<Chord>? chordCatalog = null)
    {
        ArgumentNullException.ThrowIfNull(song);

        var chordSequence = BuildChordSequence(song, section: null, tablatureMetadata, chordCatalog);
        return AnalyzeSequence(
            song.Id,
            song.Title,
            chordSequence,
            chordSkills,
            transitionSkills,
            chordCatalog);
    }

    public SongSkillAnalysisResult AnalyzeSection(
        Song song,
        SongSection section,
        IEnumerable<ChordSkill> chordSkills,
        IEnumerable<ChordTransitionSkill> transitionSkills,
        IReadOnlyList<Chord>? chordCatalog = null)
    {
        ArgumentNullException.ThrowIfNull(song);
        ArgumentNullException.ThrowIfNull(section);

        var chordSequence = BuildChordSequence(song, section, tablatureMetadata: null, chordCatalog);
        return AnalyzeSequence(
            song.Id,
            $"{song.Title} — {section.Name}",
            chordSequence,
            chordSkills,
            transitionSkills,
            chordCatalog);
    }

    private SongSkillAnalysisResult AnalyzeSequence(
        Guid songId,
        string songTitle,
        IReadOnlyList<string> chordSequence,
        IEnumerable<ChordSkill> chordSkills,
        IEnumerable<ChordTransitionSkill> transitionSkills,
        IReadOnlyList<Chord>? chordCatalog)
    {
        var catalog = (chordCatalog is { Count: > 0 } ? chordCatalog : DefaultChordCatalog.All)
            .ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        var chordSkillMap = chordSkills
            .GroupBy(s => s.ChordId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var transitionSkillMap = transitionSkills
            .GroupBy(t => (t.FromChordId.ToUpperInvariant(), t.ToChordId.ToUpperInvariant()))
            .ToDictionary(g => g.Key, g => g.First());

        var uniqueChords = chordSequence
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var directedPairs = ExtractDirectedPairs(chordSequence);
        var rawRecommendations = new List<SongSkillRecommendation>();
        var readinessComponents = new List<double>();

        // 1. Evaluate chords in the song
        foreach (var chordId in uniqueChords)
        {
            var displaySymbol = catalog.TryGetValue(chordId, out var catalogChord)
                ? catalogChord.Symbol
                : chordId;

            if (!chordSkillMap.TryGetValue(chordId, out var skill) || skill.TotalAttempts == 0)
            {
                readinessComponents.Add(0.0);
                rawRecommendations.Add(new SongSkillRecommendation(
                    SongRecommendationKind.UnlearnedChord,
                    PriorityRank: 0,
                    SeverityScore: 150.0,
                    Title: $"Изучить аккорд {displaySymbol}",
                    Reason: "Аккорд ещё не изучался в тренажёре",
                    RecommendedModule: PracticeModuleType.Chords,
                    DeepLinkRoute: $"/chords?chordId={Uri.EscapeDataString(chordId)}",
                    TargetChordId: chordId));
            }
            else
            {
                readinessComponents.Add(skill.OverallMastery);
                if (skill.OverallMastery < WeakChordMasteryThreshold)
                {
                    var severity = 75.0 + (1.0 - skill.OverallMastery) * 35.0;
                    rawRecommendations.Add(new SongSkillRecommendation(
                        SongRecommendationKind.WeakChord,
                        PriorityRank: 0,
                        SeverityScore: severity,
                        Title: $"Закрепить аккорд {displaySymbol}",
                        Reason: $"Текущее освоение {skill.OverallMastery * 100:F0}% (рекомендуется от {WeakChordMasteryThreshold * 100:F0}%)",
                        RecommendedModule: PracticeModuleType.Chords,
                        DeepLinkRoute: $"/chords?chordId={Uri.EscapeDataString(chordId)}",
                        TargetChordId: chordId));
                }
            }
        }

        // 2. Evaluate sequential directed transitions (A -> B strictly separated from B -> A)
        foreach (var (fromId, toId) in directedPairs)
        {
            var fromSymbol = catalog.TryGetValue(fromId, out var fc) ? fc.Symbol : fromId;
            var toSymbol = catalog.TryGetValue(toId, out var tc) ? tc.Symbol : toId;
            var key = (fromId.ToUpperInvariant(), toId.ToUpperInvariant());

            if (!transitionSkillMap.TryGetValue(key, out var pairSkill) || pairSkill.TotalAttempts == 0)
            {
                readinessComponents.Add(0.35);
                rawRecommendations.Add(new SongSkillRecommendation(
                    SongRecommendationKind.SlowOrWeakTransition,
                    PriorityRank: 0,
                    SeverityScore: 55.0,
                    Title: $"Потренировать переход {fromSymbol} → {toSymbol}",
                    Reason: "Переход встречается в песне и ещё не отрабатывался",
                    RecommendedModule: PracticeModuleType.Transitions,
                    DeepLinkRoute: $"/transitions?from={Uri.EscapeDataString(fromId)}&to={Uri.EscapeDataString(toId)}",
                    FromChordId: fromId,
                    ToChordId: toId));
                continue;
            }

            var isSlow = pairSkill.MedianTransitionTimeMs > SlowTransitionMsThreshold;
            var isErrorProne = pairSkill.SuccessRate < WeakTransitionSuccessThreshold;

            var speedReadiness = pairSkill.MedianTransitionTimeMs <= 0
                ? 1.0
                : Math.Clamp(SlowTransitionMsThreshold / pairSkill.MedianTransitionTimeMs, 0.0, 1.0);
            var pairReadiness = (pairSkill.SuccessRate + speedReadiness) / 2.0;
            readinessComponents.Add(pairReadiness);

            if (isSlow || isErrorProne)
            {
                var slowPenalty = Math.Max(0.0, pairSkill.MedianTransitionTimeMs - SlowTransitionMsThreshold) / 25.0;
                var errorPenalty = Math.Max(0.0, WeakTransitionSuccessThreshold - pairSkill.SuccessRate) * 100.0;
                var severity = 60.0 + Math.Min(45.0, slowPenalty + errorPenalty);

                var reason = isSlow && isErrorProne
                    ? $"Медленный и нестабильный переход ({pairSkill.MedianTransitionTimeMs:F0} мс, точность {pairSkill.SuccessRate * 100:F0}%)"
                    : isSlow
                        ? $"Медианное время перехода {pairSkill.MedianTransitionTimeMs:F0} мс (цель ≤ {SlowTransitionMsThreshold:F0} мс)"
                        : $"Низкая точность перехода ({pairSkill.SuccessRate * 100:F0}%)";

                rawRecommendations.Add(new SongSkillRecommendation(
                    SongRecommendationKind.SlowOrWeakTransition,
                    PriorityRank: 0,
                    SeverityScore: severity,
                    Title: $"Потренировать переход {fromSymbol} → {toSymbol}",
                    Reason: reason,
                    RecommendedModule: PracticeModuleType.Transitions,
                    DeepLinkRoute: $"/transitions?from={Uri.EscapeDataString(fromId)}&to={Uri.EscapeDataString(toId)}",
                    FromChordId: fromId,
                    ToChordId: toId));
            }
        }

        var ranked = rawRecommendations
            .OrderByDescending(r => r.SeverityScore)
            .Select((r, idx) => r with { PriorityRank = idx + 1 })
            .ToList();

        var readiness = readinessComponents.Count > 0 ? readinessComponents.Average() : 1.0;
        var summary = ranked.Count > 0
            ? $"Рекомендуем потренировать перед песней: {ranked[0].Title.ToLowerInvariant()}"
            : "Все аккорды и переходы песни освоены на хорошем уровне!";

        return new SongSkillAnalysisResult
        {
            SongId = songId,
            SongTitle = songTitle,
            UniqueChordIds = uniqueChords,
            DetectedTransitionPairs = directedPairs,
            ReadinessScore = Math.Clamp(readiness, 0.0, 1.0),
            IsReadyToPlayAtTargetTempo = ranked.Count == 0 && readiness >= 0.75,
            Recommendations = ranked,
            SummaryMessage = summary
        };
    }

    private static List<string> BuildChordSequence(
        Song song,
        SongSection? section,
        TablatureMetadata? tablatureMetadata,
        IReadOnlyList<Chord>? chordCatalog)
    {
        var catalog = (chordCatalog is { Count: > 0 } ? chordCatalog : DefaultChordCatalog.All)
            .ToDictionary(c => c.Symbol, c => c.Id, StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> rawSymbols = section is { ChordSymbols.Count: > 0 }
            ? section.ChordSymbols
            : song.ChordSymbols.Count > 0
                ? song.ChordSymbols
                : song.Sections.SelectMany(s => s.ChordSymbols);

        var list = rawSymbols.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        if (list.Count == 0 && tablatureMetadata is { DetectedChords.Count: > 0 })
        {
            list = tablatureMetadata.DetectedChords.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        }

        return list
            .Select(s =>
            {
                var trimmed = s.Trim();
                return catalog.TryGetValue(trimmed, out var canonicalId) ? canonicalId : trimmed;
            })
            .ToList();
    }

    private static IReadOnlyList<(string FromChordId, string ToChordId)> ExtractDirectedPairs(IReadOnlyList<string> sequence)
    {
        var seen = new HashSet<(string, string)>();
        var pairs = new List<(string, string)>();

        for (var i = 0; i < sequence.Count - 1; i++)
        {
            var from = sequence[i];
            var to = sequence[i + 1];
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var key = (from.ToUpperInvariant(), to.ToUpperInvariant());
            if (seen.Add(key))
            {
                pairs.Add((from, to));
            }
        }

        return pairs;
    }
}
