using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Tests;

public class AnalyticsServiceTests
{
    private static readonly Guid TestUserId = Guid.Parse("88888888-8888-8888-8888-888888888888");
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BuildReport_SeparatesAudioVerifiedFromManualAndKeepsABDistinctFromBA()
    {
        var service = new AnalyticsService();

        var sessions = new List<PracticeSession>
        {
            new() { Id = Guid.NewGuid(), UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, StartedAtUtc = Now.AddDays(-2), ActiveDurationSeconds = 600 },
            new() { Id = Guid.NewGuid(), UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, StartedAtUtc = Now.AddDays(-1), ActiveDurationSeconds = 900 },
            new() { Id = Guid.NewGuid(), UserId = TestUserId, ModuleType = PracticeModuleType.Chords, StartedAtUtc = Now, ActiveDurationSeconds = 300 }
        };

        var attempts = new List<PracticeAttempt>
        {
            // AudioVerified A -> B (G -> D): median 800 ms, 2/3 success (1 LowConfidence ignored!)
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "G", ToChordId = "D", Outcome = AttemptOutcome.Correct, VerificationMethod = VerificationMethod.AudioVerified, TransitionTimeMs = 900, Bpm = 80, CreatedAtUtc = Now.AddDays(-20) },
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "G", ToChordId = "D", Outcome = AttemptOutcome.Incorrect, VerificationMethod = VerificationMethod.AudioVerified, CreatedAtUtc = Now.AddDays(-19) },
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "G", ToChordId = "D", Outcome = AttemptOutcome.Correct, VerificationMethod = VerificationMethod.AudioVerified, TransitionTimeMs = 700, Bpm = 85, CreatedAtUtc = Now.AddDays(-2) },
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "G", ToChordId = "D", Outcome = AttemptOutcome.LowConfidence, VerificationMethod = VerificationMethod.AudioVerified, CreatedAtUtc = Now.AddDays(-2) },

            // ManualConfirmation A -> B (G -> D): faster manual self-check 400 ms, 100% success — MUST remain separate from AudioVerified!
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "G", ToChordId = "D", Outcome = AttemptOutcome.Correct, VerificationMethod = VerificationMethod.ManualConfirmation, TransitionTimeMs = 400, CreatedAtUtc = Now.AddDays(-2) },

            // Reverse direction B -> A (D -> G): slower 1400 ms, 1/1 audio
            new() { UserId = TestUserId, ModuleType = PracticeModuleType.Transitions, FromChordId = "D", ToChordId = "G", Outcome = AttemptOutcome.Correct, VerificationMethod = VerificationMethod.AudioVerified, TransitionTimeMs = 1400, Bpm = 70, CreatedAtUtc = Now.AddDays(-1) }
        };

        var report = service.BuildReport(new AnalyticsInput
        {
            UserId = TestUserId,
            Sessions = sessions,
            Attempts = attempts,
            ChordSkills =
            [
                new ChordSkill { Id = Guid.NewGuid(), UserId = TestUserId, ChordId = "G", SymbolKnowledge = 0.9, RussianNameKnowledge = 0.9, ShapeRecognition = 0.9, ShapeRecall = 0.85, AudioExecution = 0.8, LastPracticedAtUtc = Now }
            ],
            TheorySkills =
            [
                new TheorySkill { Id = Guid.NewGuid(), UserId = TestUserId, TheoryTopicId = "theory-stage-1", Status = TheoryTopicStatus.Completed, MasteryScore = 0.9 }
            ],
            Songs =
            [
                new Song { Id = Guid.NewGuid(), UserId = TestUserId, Title = "Mastered Piece", Status = SongLearningStatus.Mastered }
            ],
            NowUtc = Now,
            PeriodDays = 30
        });

        // Summary separates AudioVerified vs ManualConfirmation and excludes LowConfidence from attempt denominator
        Assert.Equal(1800, report.Summary.TotalPracticeSeconds);
        Assert.Equal(3, report.Summary.CurrentPracticeStreakDays);
        Assert.Equal(3, report.Summary.LongestPracticeStreakDays);
        Assert.Equal(4, report.Summary.AudioVerifiedAttempts); // 3 G->D + 1 D->G (LowConfidence excluded!)
        Assert.Equal(1, report.Summary.ManualConfirmationAttempts);
        Assert.Equal(75.0, report.Summary.AudioVerifiedSuccessRatePercent, precision: 1);
        Assert.Equal(100.0, report.Summary.ManualConfirmationSuccessRatePercent, precision: 1);
        Assert.Equal(1, report.Summary.MasteredChordsCount);
        Assert.Equal(1, report.Summary.CompletedTheoryTopicsCount);
        Assert.Equal(1, report.Summary.MasteredSongsCount);

        // Directed G -> D vs D -> G rows
        var gToD = report.Transitions.Single(t => t.FromChordId == "G" && t.ToChordId == "D");
        var dToG = report.Transitions.Single(t => t.FromChordId == "D" && t.ToChordId == "G");

        Assert.Equal(3, gToD.AudioVerifiedAttempts);
        Assert.Equal(800.0, gToD.AudioVerifiedMedianTimeMs); // median(900, 700)
        Assert.Equal(1, gToD.ManualAttempts);
        Assert.Equal(400.0, gToD.ManualMedianTimeMs);
        Assert.Equal(-200.0, gToD.PeriodSpeedDeltaMs); // 700 (recent half) - 900 (earlier half) = -200 ms faster!

        Assert.Equal(1, dToG.AudioVerifiedAttempts);
        Assert.Equal(1400.0, dToG.AudioVerifiedMedianTimeMs);
        Assert.True(dToG.IsProblematic);

        // Chart series remain strictly separated
        Assert.NotEmpty(report.Charts.AudioVerifiedTransitionSpeedOverTime);
        Assert.NotEmpty(report.Charts.ManualTransitionSpeedOverTime);
        Assert.Equal(400.0, report.Charts.ManualTransitionSpeedOverTime.Single().Value);
        Assert.Equal(3, report.Charts.DailyPracticeMinutes.Count);
        Assert.True(report.Charts.SkillRadar.ChordMemory > 0);
    }
}
