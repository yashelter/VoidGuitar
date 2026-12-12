using Microsoft.EntityFrameworkCore;
using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Training;
using VoidGuitar.Storage.Repositories;

namespace VoidGuitar.Storage.Tests;

public class PracticeRepositoryTests
{
    [Fact]
    public async Task RecalculateAggregatesAsync_PreservesLegacyLessonCompletionWithoutCoverageAsync()
    {
        await using SqliteInMemoryTestFixture fixture = new();
        await using VoidGuitarDbContext db = await fixture.CreateInitializedDbContextAsync();
        PracticeRepository repository = new(db);
        Guid userId = StorageDefaults.DefaultLocalUserId;
        TheorySkill skill = new()
        {
            UserId = userId,
            TheoryTopicId = "theory-stage-2",
            Status = TheoryTopicStatus.Completed
        };
        db.TheorySkills.Add(skill);
        db.PracticeAttempts.Add(new PracticeAttempt
        {
            UserId = userId,
            TheoryTopicId = skill.TheoryTopicId,
            ModuleType = PracticeModuleType.Theory,
            Outcome = AttemptOutcome.Correct
        });
        await db.SaveChangesAsync();

        await repository.RecalculateAggregatesAsync(userId);

        Assert.Equal(TheoryTopicStatus.Completed, skill.Status);
        Assert.NotNull(skill.NextReviewAtUtc);
    }

    [Fact]
    public async Task RecordAttemptAsync_ShouldBeIdempotentForDuplicateAttemptId()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using (var initDb = await fixture.CreateInitializedDbContextAsync())
        {
            // Schema and defaults initialized
        }

        var userId = StorageDefaults.DefaultLocalUserId;
        var attemptId = Guid.NewGuid();
        var timestamp = new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);

        await using (var db1 = fixture.CreateDbContext())
        {
            var repo1 = new PracticeRepository(db1);
            var firstAttempt = new PracticeAttempt
            {
                Id = attemptId,
                UserId = userId,
                ModuleType = PracticeModuleType.Chords,
                SubMode = nameof(ChordTrainerMode.NameToChord),
                TargetChordId = "Am",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                HintsUsed = 0,
                ResponseTimeMs = 1200,
                AudioConfidence = 0.92,
                CreatedAtUtc = timestamp
            };

            var firstInserted = await repo1.RecordAttemptAsync(firstAttempt);
            var secondInsertedSameContext = await repo1.RecordAttemptAsync(firstAttempt);

            Assert.True(firstInserted);
            Assert.False(secondInsertedSameContext);
        }

        // Retry with a brand new instance having the exact same Guid Id on a new DbContext
        await using (var db2 = fixture.CreateDbContext())
        {
            var repo2 = new PracticeRepository(db2);
            var duplicateAttempt = new PracticeAttempt
            {
                Id = attemptId,
                UserId = userId,
                ModuleType = PracticeModuleType.Chords,
                SubMode = nameof(ChordTrainerMode.NameToChord),
                TargetChordId = "Am",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                HintsUsed = 0,
                ResponseTimeMs = 1200,
                AudioConfidence = 0.92,
                CreatedAtUtc = timestamp
            };

            var insertedOnRetry = await repo2.RecordAttemptAsync(duplicateAttempt);
            Assert.False(insertedOnRetry);

            var allAttempts = await db2.PracticeAttempts.ToListAsync();
            Assert.Single(allAttempts);

            var chordSkill = await db2.ChordSkills.SingleAsync(s => s.UserId == userId && s.ChordId == "Am");
            Assert.Equal(1, chordSkill.TotalAttempts);
            Assert.Equal(1, chordSkill.CorrectAttempts);
            Assert.Equal(0.25, chordSkill.ShapeRecall, 6);
            Assert.Equal(0.25, chordSkill.AudioExecution, 6);
        }
    }

    [Fact]
    public async Task RecordAttemptsBatchAsync_ShouldIgnoreDuplicatesWithinBatchAndPersistedHistory()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();
        var repo = new PracticeRepository(db);
        var userId = StorageDefaults.DefaultLocalUserId;

        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);

        var seeded = await repo.RecordAttemptAsync(new PracticeAttempt
        {
            Id = id1,
            UserId = userId,
            ModuleType = PracticeModuleType.Transitions,
            FromChordId = "Am",
            ToChordId = "C",
            Outcome = AttemptOutcome.Correct,
            VerificationMethod = VerificationMethod.AudioVerified,
            TransitionTimeMs = 900,
            Bpm = 70,
            CreatedAtUtc = t0
        });
        Assert.True(seeded);

        var insertedCount = await repo.RecordAttemptsBatchAsync(
        [
            new PracticeAttempt
            {
                Id = id1, // Already in DB
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "Am",
                ToChordId = "C",
                Outcome = AttemptOutcome.Correct,
                TransitionTimeMs = 900,
                CreatedAtUtc = t0
            },
            new PracticeAttempt
            {
                Id = id2,
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "Am",
                ToChordId = "C",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                TransitionTimeMs = 700,
                Bpm = 75,
                CreatedAtUtc = t0.AddSeconds(5)
            },
            new PracticeAttempt
            {
                Id = id2, // Duplicate within same batch
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "Am",
                ToChordId = "C",
                Outcome = AttemptOutcome.Correct,
                TransitionTimeMs = 700,
                CreatedAtUtc = t0.AddSeconds(5)
            }
        ]);

        Assert.Equal(1, insertedCount);

        var skill = await db.ChordTransitionSkills.SingleAsync(t => t.UserId == userId && t.FromChordId == "Am" && t.ToChordId == "C");
        Assert.Equal(2, skill.TotalAttempts);
        Assert.Equal(2, skill.SuccessfulAttempts);
        Assert.Equal(800.0, skill.MedianTransitionTimeMs, 6);
        Assert.Equal(700.0, skill.BestTransitionTimeMs, 6);
        Assert.Equal(75, skill.MaxCleanBpm);
    }

    [Fact]
    public async Task LowConfidenceAndNoSignalAttempts_ShouldBeLoggedWithoutPenalizingSkills()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();
        var repo = new PracticeRepository(db);
        var userId = StorageDefaults.DefaultLocalUserId;
        var t0 = new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);

        await repo.RecordAttemptAsync(new PracticeAttempt
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ModuleType = PracticeModuleType.Chords,
            SubMode = nameof(ChordTrainerMode.NameToChord),
            TargetChordId = "Dm",
            Outcome = AttemptOutcome.Correct,
            VerificationMethod = VerificationMethod.AudioVerified,
            ResponseTimeMs = 1000,
            CreatedAtUtc = t0
        });

        await repo.RecordAttemptAsync(new PracticeAttempt
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ModuleType = PracticeModuleType.Chords,
            SubMode = nameof(ChordTrainerMode.NameToChord),
            TargetChordId = "Dm",
            Outcome = AttemptOutcome.LowConfidence,
            VerificationMethod = VerificationMethod.AudioVerified,
            ResponseTimeMs = 2500,
            AudioConfidence = 0.28,
            CreatedAtUtc = t0.AddSeconds(3)
        });

        await repo.RecordAttemptAsync(new PracticeAttempt
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ModuleType = PracticeModuleType.Chords,
            SubMode = nameof(ChordTrainerMode.NameToChord),
            TargetChordId = "Dm",
            Outcome = AttemptOutcome.NoSignal,
            VerificationMethod = VerificationMethod.AudioVerified,
            CreatedAtUtc = t0.AddSeconds(6)
        });

        var attempts = await repo.GetAttemptsAsync(userId, PracticeModuleType.Chords);
        Assert.Equal(3, attempts.Count);

        var skill = await db.ChordSkills.SingleAsync(s => s.UserId == userId && s.ChordId == "Dm");
        Assert.Equal(1, skill.TotalAttempts);
        Assert.Equal(1, skill.CorrectAttempts);
        Assert.Equal(0.25, skill.ShapeRecall, 6);
        Assert.Equal(0.25, skill.AudioExecution, 6);
        Assert.Equal(1000.0, skill.AverageResponseTimeMs, 6);
    }

    [Fact]
    public async Task RecalculateAggregatesAsync_ShouldMatchIncrementalResultsAcrossAllFiveAggregates()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();
        var repo = new PracticeRepository(db);
        var songRepo = new SongRepository(db);
        var chordRepo = new ChordCatalogRepository(db);
        var theoryRepo = new TheoryRepository(db);
        var userId = StorageDefaults.DefaultLocalUserId;

        var song = await songRepo.UpsertSongAsync(new Song
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = "House of the Rising Sun",
            Artist = "Traditional",
            OriginalBpm = 100,
            CurrentPracticeBpm = 70,
            ChordSymbols = ["Am", "C", "D", "F", "E7"]
        });

        // Mark theory-stage-9 skipped without attempts (must be preserved during recalculation)
        await theoryRepo.UpsertSkillAsync(new TheorySkill
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TheoryTopicId = "theory-stage-9",
            Status = TheoryTopicStatus.Skipped
        });

        var baseTime = new DateTimeOffset(2026, 11, 17, 8, 0, 0, TimeSpan.Zero);
        var timeline = new List<PracticeAttempt>
        {
            // Chords: Am across multiple sub-modes & hints, plus RussianToSymbol Dm (isolated from AudioExecution)
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Chords,
                SubMode = nameof(ChordTrainerMode.NameToChord),
                TargetChordId = "Am",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                HintsUsed = 0,
                ResponseTimeMs = 1100,
                CreatedAtUtc = baseTime
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Chords,
                SubMode = nameof(ChordTrainerMode.ShapeToName),
                TargetChordId = "Am",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.InteractiveUi,
                HintsUsed = 1,
                ResponseTimeMs = 900,
                CreatedAtUtc = baseTime.AddSeconds(10)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Chords,
                SubMode = nameof(ChordTrainerMode.RussianToSymbol),
                TargetChordId = "Dm",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.InteractiveUi,
                HintsUsed = 0,
                ResponseTimeMs = 750,
                CreatedAtUtc = baseTime.AddSeconds(20)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Chords,
                SubMode = nameof(ChordTrainerMode.SymbolToRussian),
                TargetChordId = "Am",
                Outcome = AttemptOutcome.Incorrect,
                VerificationMethod = VerificationMethod.InteractiveUi,
                HintsUsed = 0,
                ResponseTimeMs = 2000,
                CreatedAtUtc = baseTime.AddSeconds(30)
            },

            // Directed transitions: Am -> C (3 valid times -> median 820) vs C -> Am (2 valid times -> median 1150)
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "Am",
                ToChordId = "C",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                TransitionTimeMs = 950,
                Bpm = 70,
                CreatedAtUtc = baseTime.AddMinutes(1)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "Am",
                ToChordId = "C",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                TransitionTimeMs = 780,
                Bpm = 75,
                CreatedAtUtc = baseTime.AddMinutes(1).AddSeconds(5)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "Am",
                ToChordId = "C",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.ManualConfirmation,
                TransitionTimeMs = 820,
                Bpm = 80,
                CreatedAtUtc = baseTime.AddMinutes(1).AddSeconds(10)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "Am",
                ToChordId = "C",
                Outcome = AttemptOutcome.LowConfidence, // Must be ignored
                VerificationMethod = VerificationMethod.AudioVerified,
                TransitionTimeMs = 3000,
                CreatedAtUtc = baseTime.AddMinutes(1).AddSeconds(15)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "C",
                ToChordId = "Am",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                TransitionTimeMs = 1300,
                Bpm = 65,
                CreatedAtUtc = baseTime.AddMinutes(2)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "C",
                ToChordId = "Am",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                TransitionTimeMs = 1000,
                Bpm = 65,
                CreatedAtUtc = baseTime.AddMinutes(2).AddSeconds(5)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "C",
                ToChordId = "Am",
                Outcome = AttemptOutcome.Incorrect,
                VerificationMethod = VerificationMethod.AudioVerified,
                Bpm = 65,
                CreatedAtUtc = baseTime.AddMinutes(2).AddSeconds(10)
            },

            // Theory attempts: repeated successes without topic coverage do not complete the lesson
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Theory,
                SubMode = nameof(TheoryExerciseType.FindNoteOnFretboard),
                TheoryTopicId = "theory-stage-2",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.InteractiveUi,
                ResponseTimeMs = 1200,
                CreatedAtUtc = baseTime.AddMinutes(3)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Theory,
                SubMode = nameof(TheoryExerciseType.PlaySingleNote),
                TheoryTopicId = "theory-stage-2",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                ResponseTimeMs = 1400,
                CreatedAtUtc = baseTime.AddMinutes(3).AddSeconds(10)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Theory,
                SubMode = nameof(TheoryExerciseType.IdentifyFretboardPosition),
                TheoryTopicId = "theory-stage-2",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.InteractiveUi,
                ResponseTimeMs = 1000,
                CreatedAtUtc = baseTime.AddMinutes(3).AddSeconds(20)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Theory,
                SubMode = nameof(TheoryExerciseType.FindNoteOnFretboard),
                TheoryTopicId = "theory-stage-2",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.InteractiveUi,
                ResponseTimeMs = 800,
                CreatedAtUtc = baseTime.AddMinutes(3).AddSeconds(30)
            },

            // Exercises: 2 clean runs, then 1 mistake (resets streak), then 1 clean run
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Exercises,
                SubMode = nameof(ExerciseSelfAssessment.CleanAndEasy),
                ExerciseId = "ex-finger-chromatic-1234",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.ManualConfirmation,
                ResponseTimeMs = 60_000,
                Bpm = 60,
                CreatedAtUtc = baseTime.AddMinutes(4)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Exercises,
                SubMode = nameof(ExerciseSelfAssessment.CleanAndEasy),
                ExerciseId = "ex-finger-chromatic-1234",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.ManualConfirmation,
                ResponseTimeMs = 60_000,
                Bpm = 65,
                CreatedAtUtc = baseTime.AddMinutes(5)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Exercises,
                SubMode = nameof(ExerciseSelfAssessment.WithMistakes),
                ExerciseId = "ex-finger-chromatic-1234",
                Outcome = AttemptOutcome.Incorrect,
                VerificationMethod = VerificationMethod.ManualConfirmation,
                ResponseTimeMs = 45_000,
                Bpm = 70,
                CreatedAtUtc = baseTime.AddMinutes(6)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Exercises,
                SubMode = nameof(ExerciseSelfAssessment.CleanAndEasy),
                ExerciseId = "ex-finger-chromatic-1234",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.ManualConfirmation,
                ResponseTimeMs = 60_000,
                Bpm = 65,
                CreatedAtUtc = baseTime.AddMinutes(7)
            },

            // Songs: slow playthrough at 70 BPM (70%), then full playthrough at 100 BPM (100%)
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Songs,
                SongId = song.Id,
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.ManualConfirmation,
                ResponseTimeMs = 90_000,
                Bpm = 70,
                CreatedAtUtc = baseTime.AddMinutes(8)
            },
            new()
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Songs,
                SongId = song.Id,
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.ManualConfirmation,
                ResponseTimeMs = 120_000,
                Bpm = 100,
                CreatedAtUtc = baseTime.AddMinutes(10)
            }
        };

        foreach (var attempt in timeline)
        {
            Assert.True(await repo.RecordAttemptAsync(attempt));
        }

        // Set user-owned flags on Am chord skill to ensure RecalculateAggregatesAsync preserves them
        var amIncremental = await chordRepo.GetSkillAsync(userId, "Am");
        Assert.NotNull(amIncremental);
        amIncremental!.IsExcluded = true;
        amIncremental.ManualPriority = 3;
        await chordRepo.UpsertSkillAsync(amIncremental);

        // Snapshot incremental aggregates
        var incChords = (await db.ChordSkills.AsNoTracking().Where(s => s.UserId == userId).ToListAsync())
            .ToDictionary(s => s.ChordId);
        var incTransitions = (await db.ChordTransitionSkills.AsNoTracking().Where(t => t.UserId == userId).ToListAsync())
            .ToDictionary(t => (t.FromChordId, t.ToChordId));
        var incTheory = (await db.TheorySkills.AsNoTracking().Where(s => s.UserId == userId).ToListAsync())
            .ToDictionary(s => s.TheoryTopicId);
        var incExercises = (await db.ExerciseProgresses.AsNoTracking().Where(p => p.UserId == userId).ToListAsync())
            .ToDictionary(p => p.ExerciseId);
        var incSongs = (await db.SongProgresses.AsNoTracking().Where(p => p.UserId == userId).ToListAsync())
            .ToDictionary(p => p.SongId);

        // Sanity checks on incremental values
        Assert.Equal(0.25, incChords["Dm"].SymbolKnowledge, 6);
        Assert.Equal(0.0, incChords["Dm"].AudioExecution, 6);
        Assert.Equal(820.0, incTransitions[("Am", "C")].MedianTransitionTimeMs, 6);
        Assert.Equal(1150.0, incTransitions[("C", "Am")].MedianTransitionTimeMs, 6);
        Assert.Equal(2, incTransitions[("Am", "C")].AudioVerifiedAttempts);
        Assert.Equal(TheoryTopicStatus.InProgress, incTheory["theory-stage-2"].Status);
        Assert.Equal(1, incExercises["ex-finger-chromatic-1234"].ConsecutiveCleanRuns);
        Assert.Equal(65, incExercises["ex-finger-chromatic-1234"].BestCleanBpm);
        Assert.Equal(SongLearningStatus.CanPlayOriginalTempo, incSongs[song.Id].Status);
        Assert.Equal(100, incSongs[song.Id].BestTempoPercent);

        // Now corrupt/wipe aggregates to prove RecalculateAggregatesAsync rebuilds from raw PracticeAttempts
        var trackedAm = await db.ChordSkills.FirstAsync(s => s.UserId == userId && s.ChordId == "Am");
        trackedAm.ShapeRecall = 0.99;
        trackedAm.TotalAttempts = 999;
        db.ChordSkills.RemoveRange(await db.ChordSkills.Where(s => s.UserId == userId && s.ChordId == "Dm").ToListAsync());
        db.ChordTransitionSkills.RemoveRange(await db.ChordTransitionSkills.Where(t => t.UserId == userId).ToListAsync());
        db.TheorySkills.RemoveRange(await db.TheorySkills.Where(s => s.UserId == userId && s.TheoryTopicId == "theory-stage-2").ToListAsync());
        db.ExerciseProgresses.RemoveRange(await db.ExerciseProgresses.Where(p => p.UserId == userId).ToListAsync());
        db.SongProgresses.RemoveRange(await db.SongProgresses.Where(p => p.UserId == userId).ToListAsync());
        await db.SaveChangesAsync();

        await repo.RecalculateAggregatesAsync(userId);

        var recChords = (await db.ChordSkills.AsNoTracking().Where(s => s.UserId == userId).ToListAsync())
            .ToDictionary(s => s.ChordId);
        var recTransitions = (await db.ChordTransitionSkills.AsNoTracking().Where(t => t.UserId == userId).ToListAsync())
            .ToDictionary(t => (t.FromChordId, t.ToChordId));
        var recTheory = (await db.TheorySkills.AsNoTracking().Where(s => s.UserId == userId).ToListAsync())
            .ToDictionary(s => s.TheoryTopicId);
        var recExercises = (await db.ExerciseProgresses.AsNoTracking().Where(p => p.UserId == userId).ToListAsync())
            .ToDictionary(p => p.ExerciseId);
        var recSongs = (await db.SongProgresses.AsNoTracking().Where(p => p.UserId == userId).ToListAsync())
            .ToDictionary(p => p.SongId);

        Assert.Equal(incChords.Keys.OrderBy(k => k), recChords.Keys.OrderBy(k => k));
        foreach (var chordId in incChords.Keys)
        {
            var expected = incChords[chordId];
            var actual = recChords[chordId];
            Assert.NotNull(actual.NextReviewAtUtc);
            Assert.Equal(expected.RepetitionStage, actual.RepetitionStage);
            Assert.Equal(expected.NextReviewAtUtc, actual.NextReviewAtUtc);
            Assert.Equal(expected.SymbolKnowledge, actual.SymbolKnowledge, 9);
            Assert.Equal(expected.RussianNameKnowledge, actual.RussianNameKnowledge, 9);
            Assert.Equal(expected.ShapeRecognition, actual.ShapeRecognition, 9);
            Assert.Equal(expected.ShapeRecall, actual.ShapeRecall, 9);
            Assert.Equal(expected.AudioExecution, actual.AudioExecution, 9);
            Assert.Equal(expected.AverageResponseTimeMs, actual.AverageResponseTimeMs, 9);
            Assert.Equal(expected.TotalAttempts, actual.TotalAttempts);
            Assert.Equal(expected.CorrectAttempts, actual.CorrectAttempts);
            Assert.Equal(expected.ConsecutiveSuccesses, actual.ConsecutiveSuccesses);
            Assert.Equal(expected.IsExcluded, actual.IsExcluded);
            Assert.Equal(expected.ManualPriority, actual.ManualPriority);
            Assert.Equal(expected.LastPracticedAtUtc, actual.LastPracticedAtUtc);
        }

        Assert.Equal(incTransitions.Keys.OrderBy(k => k.FromChordId).ThenBy(k => k.ToChordId),
            recTransitions.Keys.OrderBy(k => k.FromChordId).ThenBy(k => k.ToChordId));
        foreach (var pair in incTransitions.Keys)
        {
            var expected = incTransitions[pair];
            var actual = recTransitions[pair];
            Assert.Equal(expected.TotalAttempts, actual.TotalAttempts);
            Assert.Equal(expected.SuccessfulAttempts, actual.SuccessfulAttempts);
            Assert.NotNull(actual.NextReviewAtUtc);
            Assert.Equal(expected.RepetitionStage, actual.RepetitionStage);
            Assert.Equal(expected.NextReviewAtUtc, actual.NextReviewAtUtc);
            Assert.Equal(expected.AudioVerifiedAttempts, actual.AudioVerifiedAttempts);
            Assert.Equal(expected.MedianTransitionTimeMs, actual.MedianTransitionTimeMs, 9);
            Assert.Equal(expected.BestTransitionTimeMs, actual.BestTransitionTimeMs, 9);
            Assert.Equal(expected.LastTransitionTimeMs, actual.LastTransitionTimeMs, 9);
            Assert.Equal(expected.MaxCleanBpm, actual.MaxCleanBpm);
            Assert.Equal(expected.CurrentWorkingBpm, actual.CurrentWorkingBpm);
            Assert.Equal(expected.LastPracticedAtUtc, actual.LastPracticedAtUtc);
        }

        Assert.Equal(TheoryTopicStatus.Skipped, recTheory["theory-stage-9"].Status);
        var expStage2 = incTheory["theory-stage-2"];
        var actStage2 = recTheory["theory-stage-2"];
        Assert.NotNull(actStage2.NextReviewAtUtc);
        Assert.Equal(expStage2.RepetitionStage, actStage2.RepetitionStage);
        Assert.Equal(expStage2.NextReviewAtUtc, actStage2.NextReviewAtUtc);
        Assert.Equal(expStage2.Status, actStage2.Status);
        Assert.Equal(expStage2.MasteryScore, actStage2.MasteryScore, 9);
        Assert.Equal(expStage2.TotalAttempts, actStage2.TotalAttempts);
        Assert.Equal(expStage2.CorrectAttempts, actStage2.CorrectAttempts);
        Assert.Equal(expStage2.AverageResponseTimeMs, actStage2.AverageResponseTimeMs, 9);

        var expEx = incExercises["ex-finger-chromatic-1234"];
        var actEx = recExercises["ex-finger-chromatic-1234"];
        Assert.Equal(expEx.CurrentWorkingBpm, actEx.CurrentWorkingBpm);
        Assert.Equal(expEx.BestCleanBpm, actEx.BestCleanBpm);
        Assert.Equal(expEx.ConsecutiveCleanRuns, actEx.ConsecutiveCleanRuns);
        Assert.Equal(expEx.TotalCompletions, actEx.TotalCompletions);
        Assert.Equal(expEx.TotalPracticeSeconds, actEx.TotalPracticeSeconds);
        Assert.Equal(expEx.LastAssessment, actEx.LastAssessment);

        var expSong = incSongs[song.Id];
        var actSong = recSongs[song.Id];
        Assert.Equal(expSong.Status, actSong.Status);
        Assert.Equal(expSong.CurrentTempoPercent, actSong.CurrentTempoPercent);
        Assert.Equal(expSong.BestTempoPercent, actSong.BestTempoPercent);
        Assert.Equal(expSong.TotalPracticeSeconds, actSong.TotalPracticeSeconds);
        Assert.Equal(expSong.PlaythroughCount, actSong.PlaythroughCount);
    }

    [Fact]
    public async Task UnsyncedAttemptsSessionsAndPlans_ShouldQueryAndUpdateCleanly()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();
        var repo = new PracticeRepository(db);
        var userId = StorageDefaults.DefaultLocalUserId;

        var session = await repo.StartSessionAsync(new PracticeSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ModuleType = PracticeModuleType.Chords,
            ModeName = "NameToChord",
            StartedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5)
        });

        var a1 = new PracticeAttempt
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            PracticeSessionId = session.Id,
            ModuleType = PracticeModuleType.Chords,
            TargetChordId = "C",
            Outcome = AttemptOutcome.Correct,
            CreatedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-4)
        };
        var a2 = new PracticeAttempt
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            PracticeSessionId = session.Id,
            ModuleType = PracticeModuleType.Chords,
            TargetChordId = "G",
            Outcome = AttemptOutcome.Correct,
            CreatedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-3)
        };

        await repo.RecordAttemptsBatchAsync([a1, a2]);

        var unsynced = await repo.GetUnsyncedAttemptsAsync(userId);
        Assert.Equal(2, unsynced.Count);

        await repo.MarkAttemptsSyncedAsync([a1.Id]);
        var remainingUnsynced = await repo.GetUnsyncedAttemptsAsync(userId);
        Assert.Single(remainingUnsynced);
        Assert.Equal(a2.Id, remainingUnsynced[0].Id);

        session.EndedAtUtc = DateTimeOffset.UtcNow;
        session.ActiveDurationSeconds = 300;
        session.TotalAttempts = 2;
        session.SuccessfulAttempts = 2;
        await repo.UpdateSessionAsync(session);

        var sessions = await repo.GetSessionsAsync(userId);
        Assert.Single(sessions);
        Assert.Equal(300, sessions[0].ActiveDurationSeconds);
    }

    [Fact]
    public async Task CoreTrainingEngines_ShouldAlignWithRepositoryPersistenceAndRecalculation()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();
        var practiceRepo = new PracticeRepository(db);
        var chordRepo = new ChordCatalogRepository(db);
        var exerciseRepo = new ExerciseRepository(db);
        var userId = StorageDefaults.DefaultLocalUserId;

        var chordEngine = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = userId,
            Mode = ChordTrainerMode.NameToChord,
            ChordPool = [DefaultChordCatalog.FindById("Em")!],
            RandomSeed = 42
        });

        var q1 = chordEngine.NextQuestion();
        var r1 = chordEngine.SubmitAnswer(q1.Chord.Id, VerificationMethod.AudioVerified, responseTimeMs: 1150, audioConfidence: 0.91);
        Assert.True(await practiceRepo.RecordAttemptAsync(r1.Attempt));

        chordEngine.RevealNextHint();
        var q2 = chordEngine.NextQuestion();
        var r2 = chordEngine.SubmitAnswer(q2.Chord.Id, VerificationMethod.ManualConfirmation, responseTimeMs: 1500);
        Assert.True(await practiceRepo.RecordAttemptAsync(r2.Attempt));

        var persistedSkill = await chordRepo.GetSkillAsync(userId, "Em");
        Assert.NotNull(persistedSkill);
        Assert.Equal(r2.UpdatedSkill.ShapeRecall, persistedSkill!.ShapeRecall, 9);
        Assert.Equal(r2.UpdatedSkill.AudioExecution, persistedSkill.AudioExecution, 9);
        Assert.Equal(r2.UpdatedSkill.TotalAttempts, persistedSkill.TotalAttempts);

        var progression = new ExerciseProgressionService();
        var exercise = DefaultExerciseCatalog.FindById("ex-finger-spider-1324")!;
        var exProgress = new ExerciseProgress
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ExerciseId = exercise.Id,
            CurrentWorkingBpm = exercise.RecommendedStartBpm
        };

        for (var i = 0; i < 3; i++)
        {
            var eval = progression.EvaluateRun(
                userId,
                exercise,
                exProgress,
                ExerciseSelfAssessment.CleanAndEasy,
                exercise.RecommendedStartBpm,
                60);
            Assert.True(await practiceRepo.RecordAttemptAsync(eval.Attempt));
        }

        var storedEx = await exerciseRepo.GetProgressAsync(userId, exercise.Id);
        Assert.NotNull(storedEx);
        Assert.Equal(3, storedEx!.ConsecutiveCleanRuns);
        Assert.Equal(exercise.RecommendedStartBpm, storedEx.CurrentWorkingBpm);

        await practiceRepo.RecalculateAggregatesAsync(userId);
        var recalculatedSkill = await chordRepo.GetSkillAsync(userId, "Em");
        var recalculatedEx = await exerciseRepo.GetProgressAsync(userId, exercise.Id);
        Assert.Equal(persistedSkill.ShapeRecall, recalculatedSkill!.ShapeRecall, 9);
        Assert.Equal(storedEx.ConsecutiveCleanRuns, recalculatedEx!.ConsecutiveCleanRuns);
    }

    [Fact]
    public async Task PracticeAttemptsWithMixedOffsetsAndPlans_ShouldFilterOrderAndMutateJsonCleanly()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();
        var repo = new PracticeRepository(db);
        var userId = StorageDefaults.DefaultLocalUserId;

        var utcMorning = new DateTimeOffset(2026, 11, 17, 6, 0, 0, TimeSpan.Zero);
        var plusThreeNoon = new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.FromHours(3)); // 09:00 UTC
        var minusFiveMorning = new DateTimeOffset(2026, 11, 17, 6, 0, 0, TimeSpan.FromHours(-5)); // 11:00 UTC

        await repo.RecordAttemptsBatchAsync(
        [
            new PracticeAttempt { Id = Guid.NewGuid(), UserId = userId, ModuleType = PracticeModuleType.Chords, TargetChordId = "C", Outcome = AttemptOutcome.Correct, CreatedAtUtc = utcMorning },
            new PracticeAttempt { Id = Guid.NewGuid(), UserId = userId, ModuleType = PracticeModuleType.Chords, TargetChordId = "G", Outcome = AttemptOutcome.Correct, CreatedAtUtc = plusThreeNoon },
            new PracticeAttempt { Id = Guid.NewGuid(), UserId = userId, ModuleType = PracticeModuleType.Chords, TargetChordId = "D", Outcome = AttemptOutcome.Correct, CreatedAtUtc = minusFiveMorning }
        ]);

        var filtered = await repo.GetAttemptsAsync(
            userId,
            fromUtc: new DateTimeOffset(2026, 11, 17, 8, 0, 0, TimeSpan.Zero),
            toUtc: new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.Zero));

        Assert.Single(filtered);
        Assert.Equal("G", filtered[0].TargetChordId);

        var plan = new PracticePlan
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            PlanDate = new DateOnly(2026, 11, 17),
            PlannedDurationMinutes = 15,
            Blocks =
            [
                new PracticePlanBlock { OrderIndex = 1, ModuleType = PracticeModuleType.Chords, Title = "Chords", DurationMinutes = 5 }
            ]
        };
        await repo.SavePlanAsync(plan);

        // Track in-place mutation inside JSON-serialized Blocks
        var trackedPlan = await db.PracticePlans.FirstAsync(p => p.Id == plan.Id);
        trackedPlan.Blocks[0].IsCompleted = true;
        trackedPlan.Status = PracticePlanStatus.Completed;
        await db.SaveChangesAsync();

        var reloaded = await repo.GetPlanForDateAsync(userId, new DateOnly(2026, 11, 17));
        Assert.NotNull(reloaded);
        Assert.Equal(PracticePlanStatus.Completed, reloaded!.Status);
        Assert.True(reloaded.Blocks[0].IsCompleted);
    }
}
