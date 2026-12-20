using Microsoft.EntityFrameworkCore;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Storage.Backup;
using VoidGuitar.Storage.Repositories;

namespace VoidGuitar.Storage.Tests;

public class DataExportImportTests
{
    [Fact]
    public async Task BackupZip_RestoresTabContentFromArchiveAsync()
    {
        Guid userId = StorageDefaults.DefaultLocalUserId;
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoidGuitar", "tabs");
        Directory.CreateDirectory(directory);
        byte[] content = Guid.NewGuid().ToByteArray();
        string source = Path.Combine(directory, $"{Guid.NewGuid():N}.gp");
        string restored = Path.Combine(directory, $"{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))}.gp");
        try
        {
            await File.WriteAllBytesAsync(source, content);
            await using SqliteInMemoryTestFixture fixture = new();
            await using VoidGuitarDbContext db = await fixture.CreateInitializedDbContextAsync();
            SongRepository songs = new(db);
            DataExportImportService backups = new(db, new PracticeRepository(db), songs,
                new ChordCatalogRepository(db), new DatabaseInitializer(db));
            await songs.UpsertSongAsync(new Song
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Files = [new SongFile { Id = Guid.NewGuid(), FileName = "song.gp", StoragePath = source }]
            });

            byte[] zip = await backups.ExportBackupZipAsync(userId);
            File.Delete(source);
            await backups.DeleteUserProfileDataAsync(userId);
            await backups.ImportBackupZipAsync(zip);

            Assert.Equal(restored, (await db.SongFiles.SingleAsync()).StoragePath);
            Assert.Equal(content, await File.ReadAllBytesAsync(restored));
        }
        finally
        {
            File.Delete(source);
            File.Delete(restored);
        }
    }

    [Fact]
    public async Task ExportAndImportZipAndJson_RoundTripShouldMatchAllSkillsSongsAndAttempts()
    {
        var userId = StorageDefaults.DefaultLocalUserId;
        var baseTime = new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);

        byte[] zipBytes;
        string jsonPayload;
        ChordSkill expectedAmSkill;
        ChordTransitionSkill expectedTransition;
        TheorySkill expectedTheory;
        TheorySkill expectedSkippedTheory;
        ExerciseProgress expectedExercise;
        Song expectedSong;
        SongProgress expectedSongProgress;
        List<PracticeAttempt> expectedAttempts;

        await using (var sourceFixture = new SqliteInMemoryTestFixture())
        await using (var db = await sourceFixture.CreateInitializedDbContextAsync())
        {
            var chordRepo = new ChordCatalogRepository(db);
            var theoryRepo = new TheoryRepository(db);
            var exerciseRepo = new ExerciseRepository(db);
            var songRepo = new SongRepository(db);
            var settingsRepo = new SettingsRepository(db);
            var practiceRepo = new PracticeRepository(db);
            var backupService = new DataExportImportService(
                db,
                practiceRepo,
                songRepo,
                chordRepo,
                new DatabaseInitializer(db));

            var user = await settingsRepo.GetDefaultUserAsync();
            user.DisplayName = "Alex Guitarist";
            user.Email = "alex@example.com";
            await settingsRepo.UpsertUserAsync(user);

            var userSettings = await settingsRepo.GetUserSettingsAsync(userId);
            userSettings.Theme = ThemePreference.Dark;
            userSettings.DailyGoalMinutes = 30;
            userSettings.ExcludedChordIds = ["F#m"];
            userSettings.PrioritizedChordIds = ["Bm", "F"];
            await settingsRepo.SaveUserSettingsAsync(userSettings);

            await settingsRepo.SaveCustomTuningAsync(userId, Tuning.CreateCustom(
                "custom-c", "C Standard", "Строй До", [36, 41, 46, 51, 55, 60]));

            var device = await settingsRepo.GetDeviceSettingsAsync(userId);
            device.NoiseFloorDb = -63.0;
            await settingsRepo.SaveDeviceSettingsAsync(device);

            await chordRepo.UpsertCustomChordAsync(new Chord
            {
                Id = "Cadd9-custom",
                Symbol = "Cadd9",
                RussianName = "До эдд-девять",
                EnglishName = "C Add 9",
                Type = ChordType.Add9,
                RootNote = PitchClass.C,
                Notes = [PitchClass.C, PitchClass.E, PitchClass.G, PitchClass.D],
                IntervalFormula = ["1", "3", "5", "9"],
                Difficulty = 2,
                SortOrder = 99,
                Shapes =
                [
                    new ChordShape
                    {
                        Id = "Cadd9-open",
                        Name = "Open Cadd9",
                        VariantIndex = 1,
                        Positions = [new(6, -1), new(5, 3, FingerNumber.Middle, true), new(4, 2, FingerNumber.Index), new(3, 0), new(2, 3, FingerNumber.Ring), new(1, 3, FingerNumber.Pinky)]
                    }
                ]
            });

            Guid focusId = Guid.NewGuid();
            var song = await songRepo.UpsertSongAsync(new Song
            {
                Repertoire = new RepertoireEntry("Blackbird", DateTimeOffset.UnixEpoch, new(3), focusId),
                Id = Guid.NewGuid(),
                UserId = userId,
                Title = "Blackbird",
                Artist = "The Beatles",
                OriginalBpm = 94,
                CurrentPracticeBpm = 70,
                ChordSymbols = ["G", "Am7", "C", "D"],
                Files =
                [
                    new SongFile
                    {
                        Id = Guid.NewGuid(),
                        FileName = "blackbird.gp5",
                        FileExtension = ".gp5",
                        StoragePath = "tabs/blackbird.gp5",
                        TotalBars = 48,
                        TrackCount = 2
                    }
                ],
                Sections =
                [
                    new SongSection
                    {
                        Id = focusId,
                        Name = "Verse Riff",
                        Kind = SongSectionKind.Riff,
                        StartBar = 1,
                        EndBar = 8,
                        CurrentBpm = 65,
                        TargetBpm = 94,
                        ChordSymbols = ["G", "Am7"]
                    }
                ]
            });

            var session = await practiceRepo.StartSessionAsync(new PracticeSession
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.DailyWorkout,
                StartedAtUtc = baseTime,
                EndedAtUtc = baseTime.AddMinutes(20),
                ActiveDurationSeconds = 1200,
                TotalAttempts = 5,
                SuccessfulAttempts = 5
            });

            await practiceRepo.SavePlanAsync(new PracticePlan
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                PlanDate = new DateOnly(2026, 11, 17),
                PlannedDurationMinutes = 20,
                Status = PracticePlanStatus.Completed,
                Blocks =
                [
                    new PracticePlanBlock
                    {
                        OrderIndex = 1,
                        ModuleType = PracticeModuleType.Chords,
                        Title = "Am + Transitions",
                        DurationMinutes = 10,
                        IsCompleted = true
                    }
                ]
            });

            await practiceRepo.RecordAttemptsBatchAsync(
            [
                new PracticeAttempt
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    PracticeSessionId = session.Id,
                    ModuleType = PracticeModuleType.Chords,
                    SubMode = nameof(ChordTrainerMode.NameToChord),
                    TargetChordId = "Am",
                    Outcome = AttemptOutcome.Correct,
                    VerificationMethod = VerificationMethod.AudioVerified,
                    ResponseTimeMs = 1100,
                    CreatedAtUtc = baseTime
                },
                new PracticeAttempt
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    PracticeSessionId = session.Id,
                    ModuleType = PracticeModuleType.Transitions,
                    FromChordId = "Am",
                    ToChordId = "C",
                    Outcome = AttemptOutcome.Correct,
                    VerificationMethod = VerificationMethod.AudioVerified,
                    TransitionTimeMs = 820,
                    Bpm = 75,
                    CreatedAtUtc = baseTime.AddSeconds(10)
                },
                new PracticeAttempt
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    PracticeSessionId = session.Id,
                    ModuleType = PracticeModuleType.Theory,
                    SubMode = nameof(TheoryExerciseType.FindNoteOnFretboard),
                    TheoryTopicId = "theory-stage-2",
                    Outcome = AttemptOutcome.Correct,
                    VerificationMethod = VerificationMethod.InteractiveUi,
                    ResponseTimeMs = 950,
                    CreatedAtUtc = baseTime.AddSeconds(20)
                },
                new PracticeAttempt
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    PracticeSessionId = session.Id,
                    ModuleType = PracticeModuleType.Exercises,
                    SubMode = nameof(ExerciseSelfAssessment.CleanAndEasy),
                    ExerciseId = "ex-finger-chromatic-1234",
                    Outcome = AttemptOutcome.Correct,
                    VerificationMethod = VerificationMethod.ManualConfirmation,
                    ResponseTimeMs = 60_000,
                    Bpm = 65,
                    CreatedAtUtc = baseTime.AddSeconds(30)
                },
                new PracticeAttempt
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    PracticeSessionId = session.Id,
                    ModuleType = PracticeModuleType.Songs,
                    SongId = song.Id,
                    Outcome = AttemptOutcome.Correct,
                    VerificationMethod = VerificationMethod.ManualConfirmation,
                    ResponseTimeMs = 120_000,
                    Bpm = 75,
                    CreatedAtUtc = baseTime.AddSeconds(40)
                }
            ]);

            var amSkill = await chordRepo.GetSkillAsync(userId, "Am");
            Assert.NotNull(amSkill);
            amSkill!.ManualPriority = 2;
            await chordRepo.UpsertSkillAsync(amSkill);

            await theoryRepo.UpsertSkillAsync(new TheorySkill
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TheoryTopicId = "theory-stage-9",
                Status = TheoryTopicStatus.Skipped
            });

            expectedAmSkill = (await chordRepo.GetSkillAsync(userId, "Am"))!;
            expectedTransition = (await chordRepo.GetTransitionSkillAsync(userId, "Am", "C"))!;
            expectedTheory = (await theoryRepo.GetSkillAsync(userId, "theory-stage-2"))!;
            expectedSkippedTheory = (await theoryRepo.GetSkillAsync(userId, "theory-stage-9"))!;
            expectedExercise = (await exerciseRepo.GetProgressAsync(userId, "ex-finger-chromatic-1234"))!;
            expectedSong = (await songRepo.GetByIdAsync(song.Id))!;
            expectedSongProgress = (await songRepo.GetProgressAsync(userId, song.Id))!;
            expectedAttempts = (await practiceRepo.GetAttemptsAsync(userId)).OrderBy(a => a.Id).ToList();

            jsonPayload = await backupService.ExportBackupJsonAsync(userId);
            zipBytes = await backupService.ExportBackupZipAsync(userId);

            // Verify DeleteUserProfileDataAsync clears user data and cleanly re-seeds defaults
            await backupService.DeleteUserProfileDataAsync(userId, reseedLocalDefaults: true);

            Assert.Empty(await db.PracticeAttempts.ToListAsync());
            Assert.Empty(await db.Songs.ToListAsync());
            Assert.Empty(await db.ChordSkills.ToListAsync());
            Assert.Equal(35, await db.Chords.CountAsync()); // Built-in catalog preserved
            Assert.Single(await db.Users.ToListAsync()); // Fresh default user re-seeded
            Assert.Equal("Гитарист", (await db.Users.SingleAsync()).DisplayName);
        }

        // Import ZIP into a fresh target DB (with pre-existing local DeviceSettings that MUST NOT be clobbered)
        await using (var targetFixture = new SqliteInMemoryTestFixture())
        await using (var targetDb = await targetFixture.CreateInitializedDbContextAsync())
        {
            var chordRepo = new ChordCatalogRepository(targetDb);
            var theoryRepo = new TheoryRepository(targetDb);
            var exerciseRepo = new ExerciseRepository(targetDb);
            var songRepo = new SongRepository(targetDb);
            var settingsRepo = new SettingsRepository(targetDb);
            var practiceRepo = new PracticeRepository(targetDb);
            var backupService = new DataExportImportService(
                targetDb,
                practiceRepo,
                songRepo,
                chordRepo,
                new DatabaseInitializer(targetDb));

            var localDevice = await settingsRepo.GetDeviceSettingsAsync(userId);
            localDevice.InputMode = AudioSourceMode.AudioInterface;
            localDevice.NoiseFloorDb = -71.0;
            await settingsRepo.SaveDeviceSettingsAsync(localDevice);

            var importResult = await backupService.ImportBackupZipAsync(zipBytes);
            Assert.Equal(5, importResult.ImportedAttemptsCount);
            Assert.Equal(0, importResult.SkippedDuplicateAttemptsCount);
            Assert.Equal(1, importResult.ImportedSongsCount);
            Assert.Equal(1, importResult.ImportedSessionsCount);
            Assert.Equal(1, importResult.ImportedPlansCount);
            Assert.Equal(1, importResult.ImportedCustomChordsCount);

            // Re-importing JSON must deduplicate cleanly with 0 new attempts
            var secondImport = await backupService.ImportBackupJsonAsync(jsonPayload);
            Assert.Equal(0, secondImport.ImportedAttemptsCount);
            Assert.Equal(5, secondImport.SkippedDuplicateAttemptsCount);

            var restoredUser = await settingsRepo.GetUserAsync(userId);
            Assert.NotNull(restoredUser);
            Assert.Equal("Alex Guitarist", restoredUser!.DisplayName);

            var restoredSettings = await settingsRepo.GetUserSettingsAsync(userId);
            Assert.Equal(ThemePreference.Dark, restoredSettings.Theme);
            Assert.Equal(30, restoredSettings.DailyGoalMinutes);
            Assert.Equal(["F#m"], restoredSettings.ExcludedChordIds);
            Assert.Equal(["Bm", "F"], restoredSettings.PrioritizedChordIds);

            var restoredTunings = await settingsRepo.GetCustomTuningsAsync(userId);
            Assert.Single(restoredTunings);
            Assert.Equal("custom-c", restoredTunings[0].Id);

            // Local DeviceSettings remained untouched!
            var untouchedDevice = await settingsRepo.GetDeviceSettingsAsync(userId);
            Assert.Equal(AudioSourceMode.AudioInterface, untouchedDevice.InputMode);
            Assert.Equal(-71.0, untouchedDevice.NoiseFloorDb);

            var restoredAmSkill = await chordRepo.GetSkillAsync(userId, "Am");
            Assert.NotNull(restoredAmSkill);
            Assert.Equal(expectedAmSkill.ShapeRecall, restoredAmSkill!.ShapeRecall, 9);
            Assert.Equal(expectedAmSkill.AudioExecution, restoredAmSkill.AudioExecution, 9);
            Assert.Equal(expectedAmSkill.ManualPriority, restoredAmSkill.ManualPriority);
            Assert.Equal(expectedAmSkill.RepetitionStage, restoredAmSkill.RepetitionStage);
            Assert.Equal(expectedAmSkill.IntervalDays, restoredAmSkill.IntervalDays);
            Assert.Equal(expectedAmSkill.NextReviewAtUtc, restoredAmSkill.NextReviewAtUtc);

            var restoredTransition = await chordRepo.GetTransitionSkillAsync(userId, "Am", "C");
            Assert.NotNull(restoredTransition);
            Assert.Equal(expectedTransition.MedianTransitionTimeMs, restoredTransition!.MedianTransitionTimeMs, 9);
            Assert.Equal(expectedTransition.MaxCleanBpm, restoredTransition.MaxCleanBpm);

            var restoredTheory = await theoryRepo.GetSkillAsync(userId, "theory-stage-2");
            var restoredSkipped = await theoryRepo.GetSkillAsync(userId, "theory-stage-9");
            Assert.Equal(expectedTheory.MasteryScore, restoredTheory!.MasteryScore, 9);
            Assert.Equal(TheoryTopicStatus.Skipped, restoredSkipped!.Status);

            var restoredExercise = await exerciseRepo.GetProgressAsync(userId, "ex-finger-chromatic-1234");
            Assert.Equal(expectedExercise.BestCleanBpm, restoredExercise!.BestCleanBpm);
            Assert.Equal(expectedExercise.ConsecutiveCleanRuns, restoredExercise.ConsecutiveCleanRuns);

            var restoredSong = await songRepo.GetByIdAsync(expectedSong.Id);
            Assert.NotNull(restoredSong);
            Assert.Equal(expectedSong.Repertoire, restoredSong.Repertoire);
            Assert.Equal(3, restoredSong.Repertoire?.Progress.Completed);
            Assert.Equal(restoredSong.Sections.Single().Id, restoredSong.Repertoire?.SectionId);
            Assert.Equal(expectedSong.Title, restoredSong!.Title);
            Assert.Single(restoredSong.Files);
            Assert.Single(restoredSong.Sections);

            var restoredSongProgress = await songRepo.GetProgressAsync(userId, expectedSong.Id);
            Assert.Equal(expectedSongProgress.BestTempoPercent, restoredSongProgress!.BestTempoPercent);
            Assert.Equal(expectedSongProgress.Status, restoredSongProgress.Status);

            var restoredAttempts = (await practiceRepo.GetAttemptsAsync(userId)).OrderBy(a => a.Id).ToList();
            Assert.Equal(expectedAttempts.Count, restoredAttempts.Count);
            Assert.Equal(expectedAttempts.Select(a => a.Id), restoredAttempts.Select(a => a.Id));

            Assert.NotNull(await chordRepo.GetByIdAsync("Cadd9-custom"));
        }
    }

    [Fact]
    public async Task ImportBackup_WithMalformedOrUnsupportedSchema_ShouldThrowInvalidDataException()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();
        var service = new DataExportImportService(
            db,
            new PracticeRepository(db),
            new SongRepository(db),
            new ChordCatalogRepository(db),
            new DatabaseInitializer(db));

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportBackupJsonAsync(""));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportBackupJsonAsync("{not-json"));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportBackupJsonAsync("{\"schemaVersion\": 999}"));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportBackupZipAsync([1, 2, 3, 4]));
    }
}
