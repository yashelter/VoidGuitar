using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Storage.Repositories;

namespace VoidGuitar.Storage.Tests;

public class RepositoriesTests
{
    [Fact]
    public async Task AddVoidGuitarStorage_WithRealSqliteFile_ShouldInitializeAndPersistAcrossScopes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "VoidGuitarTests", Guid.NewGuid().ToString("N"));
        var dbPath = Path.Combine(tempDir, "nested", "voidguitar.db");

        try
        {
            var services = new ServiceCollection();
            services.AddVoidGuitarStorage(dbPath);
            await using var provider = services.BuildServiceProvider();

            await using (var scope1 = provider.CreateAsyncScope())
            {
                var initializer = scope1.ServiceProvider.GetRequiredService<DatabaseInitializer>();
                await initializer.EnsureInitializedAsync();

                var chords = scope1.ServiceProvider.GetRequiredService<IChordCatalogRepository>();
                var allChords = await chords.GetAllAsync();
                Assert.Equal(25, allChords.Count);

                var settingsRepo = scope1.ServiceProvider.GetRequiredService<ISettingsRepository>();
                var user = await settingsRepo.GetDefaultUserAsync();
                await settingsRepo.SaveCustomTuningAsync(user.Id, Tuning.CreateCustom(
                    "custom-open-d",
                    "Open D",
                    "Открытый Ре",
                    [38, 45, 50, 54, 57, 62]));
            }

            Assert.True(File.Exists(dbPath));

            await using (var scope2 = provider.CreateAsyncScope())
            {
                var settingsRepo = scope2.ServiceProvider.GetRequiredService<ISettingsRepository>();
                var user = await settingsRepo.GetDefaultUserAsync();
                var tunings = await settingsRepo.GetCustomTuningsAsync(user.Id);
                Assert.Single(tunings);
                Assert.Equal("custom-open-d", tunings[0].Id);
                Assert.Equal([38, 45, 50, 54, 57, 62], tunings[0].OpenStringMidiNotes);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ChordCatalogTheoryAndExerciseRepositories_ShouldSupportQueryAndCustomMutations()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();

        var chordRepo = new ChordCatalogRepository(db);
        var theoryRepo = new TheoryRepository(db);
        var exerciseRepo = new ExerciseRepository(db);

        var minorChords = await chordRepo.SearchAsync(type: ChordType.Minor, maxDifficulty: 2);
        Assert.Contains(minorChords, c => c.Id == "Am");
        Assert.DoesNotContain(minorChords, c => c.Id == "Bm"); // Difficulty 3

        var russianQuery = await chordRepo.SearchAsync(query: "Ля минор");
        Assert.Contains(russianQuery, c => c.Id == "Am");

        var custom = new Chord
        {
            Id = "Gadd9-custom",
            Symbol = "Gadd9",
            RussianName = "Соль эдд-девять",
            EnglishName = "G Add 9",
            Type = ChordType.Add9,
            RootNote = PitchClass.G,
            Notes = [PitchClass.G, PitchClass.B, PitchClass.D, PitchClass.A],
            IntervalFormula = ["1", "3", "5", "9"],
            Difficulty = 2,
            SortOrder = 100,
            Shapes =
            [
                new ChordShape
                {
                    Id = "Gadd9-open",
                    Name = "Open Cadd9 shape",
                    VariantIndex = 1,
                    Positions =
                    [
                        new(6, 3, FingerNumber.Middle, true),
                        new(5, 2, FingerNumber.Index),
                        new(4, 0),
                        new(3, 2, FingerNumber.Ring),
                        new(2, 3, FingerNumber.Pinky),
                        new(1, 3, FingerNumber.Pinky)
                    ]
                }
            ]
        };

        await chordRepo.UpsertCustomChordAsync(custom);
        var loadedCustom = await chordRepo.GetByIdAsync("Gadd9-custom");
        Assert.NotNull(loadedCustom);
        Assert.True(loadedCustom!.IsCustom);
        Assert.Single(loadedCustom.Shapes);

        Assert.False(await chordRepo.DeleteCustomChordAsync("Am"));
        Assert.True(await chordRepo.DeleteCustomChordAsync("Gadd9-custom"));

        var topics = await theoryRepo.GetTopicsAsync();
        Assert.Equal(9, topics.Count);
        Assert.Equal(1, topics[0].StageOrder);

        var rhythmExercises = await exerciseRepo.GetAllAsync(ExerciseCategory.Rhythm);
        Assert.Equal(3, rhythmExercises.Count);
    }

    [Fact]
    public async Task SongRepository_ShouldCrudSongsFilesAndSectionsCleanly()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();
        var songRepo = new SongRepository(db);
        var userId = StorageDefaults.DefaultLocalUserId;

        var song = new Song
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = "Nothing Else Matters",
            Artist = "Metallica",
            Genre = "Rock",
            OriginalBpm = 142,
            CurrentPracticeBpm = 90,
            ChordSymbols = ["Em", "D", "C", "G", "B7"],
            Files =
            [
                new SongFile
                {
                    Id = Guid.NewGuid(),
                    FileName = "nem.gp5",
                    FileExtension = ".gp5",
                    StoragePath = "tabs/nem.gp5",
                    TotalBars = 120,
                    TrackCount = 6
                }
            ],
            Sections =
            [
                new SongSection
                {
                    Id = Guid.NewGuid(),
                    Name = "Intro Arpeggio",
                    Kind = SongSectionKind.Intro,
                    StartBar = 1,
                    EndBar = 12,
                    CurrentBpm = 80,
                    TargetBpm = 142,
                    ChordSymbols = ["Em"]
                }
            ]
        };

        await songRepo.UpsertSongAsync(song);
        var loaded = await songRepo.GetByIdAsync(song.Id);
        Assert.NotNull(loaded);
        Assert.Single(loaded!.Files);
        Assert.Single(loaded.Sections);

        // Update song: add a second section and change status
        loaded.Sections.Add(new SongSection
        {
            Id = Guid.NewGuid(),
            Name = "Solo",
            Kind = SongSectionKind.Solo,
            StartBar = 80,
            EndBar = 96,
            CurrentBpm = 70,
            TargetBpm = 142,
            ChordSymbols = ["Em", "C", "D"]
        });
        await songRepo.UpsertSongAsync(loaded);

        var updated = await songRepo.GetByIdAsync(song.Id);
        Assert.NotNull(updated);
        Assert.Equal(2, updated!.Sections.Count);

        await songRepo.UpdateStatusAsync(song.Id, SongLearningStatus.Learning);
        var learningSongs = await songRepo.GetSongsAsync(userId, SongLearningStatus.Learning, search: "Metallica");
        Assert.Single(learningSongs);

        Assert.True(await songRepo.DeleteSongAsync(song.Id));
        Assert.Null(await songRepo.GetByIdAsync(song.Id));
    }

    [Fact]
    public async Task SettingsRepository_ShouldKeepDeviceSettingsIsolatedPerDeviceAndPersistUserSettings()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();
        var settingsRepo = new SettingsRepository(db);
        var user = await settingsRepo.GetDefaultUserAsync();

        var userSettings = await settingsRepo.GetUserSettingsAsync(user.Id);
        userSettings.Theme = ThemePreference.Dark;
        userSettings.DailyGoalMinutes = 30;
        userSettings.DefaultVerificationMode = ChordVerificationMode.Strict;
        await settingsRepo.SaveUserSettingsAsync(userSettings);

        var phoneDevice = await settingsRepo.GetDeviceSettingsAsync(user.Id, "android-pixel-9");
        phoneDevice.InputMode = AudioSourceMode.Microphone;
        phoneDevice.NoiseFloorDb = -52.0;
        phoneDevice.MeasuredLatencyMs = 38.0;
        await settingsRepo.SaveDeviceSettingsAsync(phoneDevice);

        var pcDevice = await settingsRepo.GetDeviceSettingsAsync(user.Id, "windows-focusrite");
        pcDevice.InputMode = AudioSourceMode.AudioInterface;
        pcDevice.NoiseFloorDb = -68.0;
        pcDevice.MeasuredLatencyMs = 14.0;
        await settingsRepo.SaveDeviceSettingsAsync(pcDevice);

        var reloadedUserSettings = await settingsRepo.GetUserSettingsAsync(user.Id);
        var reloadedPhone = await settingsRepo.GetDeviceSettingsAsync(user.Id, "android-pixel-9");
        var reloadedPc = await settingsRepo.GetDeviceSettingsAsync(user.Id, "windows-focusrite");

        Assert.Equal(ThemePreference.Dark, reloadedUserSettings.Theme);
        Assert.Equal(30, reloadedUserSettings.DailyGoalMinutes);
        Assert.Equal(ChordVerificationMode.Strict, reloadedUserSettings.DefaultVerificationMode);

        Assert.Equal(AudioSourceMode.Microphone, reloadedPhone.InputMode);
        Assert.Equal(-52.0, reloadedPhone.NoiseFloorDb);
        Assert.Equal(AudioSourceMode.AudioInterface, reloadedPc.InputMode);
        Assert.Equal(-68.0, reloadedPc.NoiseFloorDb);
    }
}
