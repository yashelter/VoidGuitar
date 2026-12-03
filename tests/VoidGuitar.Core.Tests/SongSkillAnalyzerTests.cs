using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Tablature;
using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Tests;

public class SongSkillAnalyzerTests
{
    private static readonly Guid TestUserId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    [Fact]
    public void AnalyzeSong_DetectsUnlearnedChordsAndSlowDirectedTransitions()
    {
        var analyzer = new SongSkillAnalyzer();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            Title = "House of the Rising Sun (Study)",
            ChordSymbols = ["Am", "C", "D", "F", "Am", "C", "E"]
        };

        // Am, D, E are mastered; C is weak; F is completely unlearned!
        var chordSkills = new List<ChordSkill>
        {
            MakeSkill("Am", 0.90),
            MakeSkill("C", 0.45),
            MakeSkill("D", 0.85),
            MakeSkill("E", 0.85)
        };

        // C -> D is fast (650 ms), Am -> C is slow (1550 ms), C -> Am (reverse) is fast (600 ms)
        var transitions = new List<ChordTransitionSkill>
        {
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                FromChordId = "Am",
                ToChordId = "C",
                TotalAttempts = 8,
                SuccessfulAttempts = 5,
                MedianTransitionTimeMs = 1550
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                FromChordId = "C",
                ToChordId = "Am",
                TotalAttempts = 8,
                SuccessfulAttempts = 8,
                MedianTransitionTimeMs = 600
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = TestUserId,
                FromChordId = "C",
                ToChordId = "D",
                TotalAttempts = 10,
                SuccessfulAttempts = 10,
                MedianTransitionTimeMs = 650
            }
        };

        var result = analyzer.AnalyzeSong(song, chordSkills, transitions);

        Assert.False(result.IsReadyToPlayAtTargetTempo);
        Assert.Equal(["Am", "C", "D", "F", "E"], result.UniqueChordIds);

        // Unlearned F must be top-ranked chord recommendation
        Assert.Equal(SongRecommendationKind.UnlearnedChord, result.Recommendations[0].Kind);
        Assert.Equal("F", result.Recommendations[0].TargetChordId);
        Assert.Equal("/chords?chordId=F", result.Recommendations[0].DeepLinkRoute);

        // Weak C and slow Am -> C must be flagged; fast C -> D must NOT be flagged
        Assert.Contains(result.Recommendations, r => r.Kind == SongRecommendationKind.WeakChord && r.TargetChordId == "C");
        Assert.Contains(result.Recommendations, r => r.Kind == SongRecommendationKind.SlowOrWeakTransition && r.FromChordId == "Am" && r.ToChordId == "C");
        Assert.DoesNotContain(result.Recommendations, r => r.FromChordId == "C" && r.ToChordId == "D");
    }

    [Fact]
    public void AnalyzeSong_UsesTablatureDetectedChordsAndSupportsSectionAnalysis()
    {
        var analyzer = new SongSkillAnalyzer();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            Title = "Demo Tab",
            Sections =
            [
                new SongSection
                {
                    Id = Guid.NewGuid(),
                    Name = "Chorus",
                    StartBar = 9,
                    EndBar = 16,
                    ChordSymbols = ["G", "D"]
                }
            ]
        };

        var tabMeta = new TablatureMetadata
        {
            Title = "Demo Tab",
            DetectedChords = ["G", "D", "Em"]
        };

        var chordSkills = new List<ChordSkill>
        {
            MakeSkill("G", 0.90),
            MakeSkill("D", 0.90),
            MakeSkill("Em", 0.90)
        };
        var transitions = new List<ChordTransitionSkill>
        {
            new() { Id = Guid.NewGuid(), UserId = TestUserId, FromChordId = "G", ToChordId = "D", TotalAttempts = 10, SuccessfulAttempts = 10, MedianTransitionTimeMs = 550 },
            new() { Id = Guid.NewGuid(), UserId = TestUserId, FromChordId = "D", ToChordId = "Em", TotalAttempts = 10, SuccessfulAttempts = 10, MedianTransitionTimeMs = 600 }
        };

        // Section analysis passes cleanly
        var sectionResult = analyzer.AnalyzeSection(song, song.Sections[0], chordSkills, transitions);
        Assert.True(sectionResult.IsReadyToPlayAtTargetTempo);
        Assert.Empty(sectionResult.Recommendations);

        // Song falls back to section/tablature chords cleanly
        var emptyChordSong = new Song { Id = Guid.NewGuid(), UserId = TestUserId, Title = "Tab Only" };
        var tabResult = analyzer.AnalyzeSong(emptyChordSong, chordSkills, transitions, tabMeta);
        Assert.True(tabResult.IsReadyToPlayAtTargetTempo);
        Assert.Equal(["G", "D", "Em"], tabResult.UniqueChordIds);
    }

    private static ChordSkill MakeSkill(string chordId, double mastery) =>
        new()
        {
            Id = Guid.NewGuid(),
            UserId = TestUserId,
            ChordId = chordId,
            SymbolKnowledge = mastery,
            RussianNameKnowledge = mastery,
            ShapeRecognition = mastery,
            ShapeRecall = mastery,
            AudioExecution = mastery,
            TotalAttempts = 5,
            CorrectAttempts = 5
        };
}
