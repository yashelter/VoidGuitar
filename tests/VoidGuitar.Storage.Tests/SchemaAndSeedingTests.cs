using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Storage.Serialization;

namespace VoidGuitar.Storage.Tests;

public class SchemaAndSeedingTests
{
    [Fact]
    public async Task EnsureInitializedAsync_ShouldMapAll18EntitiesAndExpectedIndexes()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using var db = await fixture.CreateInitializedDbContextAsync();

        var entityTypes = db.Model.GetEntityTypes().Select(e => e.ClrType).ToHashSet();
        Type[] expectedEntities =
        [
            typeof(User),
            typeof(UserSettings),
            typeof(DeviceSettings),
            typeof(Chord),
            typeof(ChordShape),
            typeof(ChordSkill),
            typeof(ChordTransitionSkill),
            typeof(TheoryTopic),
            typeof(TheorySkill),
            typeof(Exercise),
            typeof(ExerciseProgress),
            typeof(Song),
            typeof(SongFile),
            typeof(SongSection),
            typeof(SongProgress),
            typeof(PracticeSession),
            typeof(PracticeAttempt),
            typeof(PracticePlan)
        ];

        Assert.Equal(18, expectedEntities.Length);
        Assert.Equal(19, entityTypes.Count);
        foreach (var expected in expectedEntities)
        {
            Assert.Contains(expected, entityTypes);
        }

        Assert.DoesNotContain(typeof(PracticePlanBlock), entityTypes);

        var indexNames = new List<string>();
        await using (var cmd = fixture.Connection.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'index';";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                indexNames.Add(reader.GetString(0));
            }
        }

        Assert.Contains("IX_ChordSkills_UserId_ChordId", indexNames);
        Assert.Contains("IX_ChordTransitionSkills_UserId_FromChordId_ToChordId", indexNames);
        Assert.Contains("IX_ChordTransitionSkills_FromChordId_ToChordId", indexNames);
        Assert.Contains("IX_TheorySkills_UserId_TheoryTopicId", indexNames);
        Assert.Contains("IX_ExerciseProgresses_UserId_ExerciseId", indexNames);
        Assert.Contains("IX_SongProgresses_UserId_SongId", indexNames);
        Assert.Contains("IX_PracticeAttempts_Id", indexNames);
    }

    [Fact]
    public async Task EnsureInitializedAsync_ShouldSeedAllStarterCatalogsAndDefaultsIdempotently()
    {
        await using var fixture = new SqliteInMemoryTestFixture();

        await using (var db1 = fixture.CreateDbContext())
        {
            var initializer = new DatabaseInitializer(db1);
            await initializer.EnsureInitializedAsync();
            await initializer.EnsureInitializedAsync();
        }

        await using (var db2 = fixture.CreateDbContext())
        {
            var initializer2 = new DatabaseInitializer(db2);
            await initializer2.EnsureInitializedAsync();

            var chords = await db2.Chords.Include(c => c.Shapes).ToListAsync();
            var topics = await db2.TheoryTopics.ToListAsync();
            var exercises = await db2.Exercises.ToListAsync();
            var users = await db2.Users.ToListAsync();
            var userSettings = await db2.UserSettings.ToListAsync();
            var deviceSettings = await db2.DeviceSettings.ToListAsync();

            Assert.Equal(35, chords.Count);
            Assert.Equal(DefaultChordCatalog.All.Sum(c => c.Shapes.Count), chords.Sum(c => c.Shapes.Count));
            Assert.Equal(9, topics.Count);
            Assert.Equal(15, exercises.Count);
            Assert.Single(users);
            Assert.Single(userSettings);
            Assert.Single(deviceSettings);

            Assert.Equal(StorageDefaults.DefaultLocalUserId, users[0].Id);
            Assert.Equal(users[0].Id, userSettings[0].UserId);
            Assert.Equal(users[0].Id, deviceSettings[0].UserId);

            // Verify static catalog objects were cloned, not attached directly to DbContext
            Assert.All(DefaultChordCatalog.All, staticChord =>
                Assert.Equal(EntityState.Detached, db2.Entry(staticChord).State));
        }
    }

    [Fact]
    public async Task ComplexCollectionsAndValueObjects_ShouldRoundTripThroughSqliteJson()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using (var db = await fixture.CreateInitializedDbContextAsync())
        {
            var user = await db.Users.FirstAsync();
            var settings = await db.UserSettings.FirstAsync();
            settings.ExcludedChordIds.Add("Bm");
            settings.PrioritizedChordIds.AddRange(["Am", "C", "G"]);

            var plan = new PracticePlan
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                PlanDate = new DateOnly(2026, 11, 17),
                PlannedDurationMinutes = 20,
                Status = PracticePlanStatus.Planned,
                Blocks =
                [
                    new PracticePlanBlock
                    {
                        OrderIndex = 1,
                        ModuleType = PracticeModuleType.Exercises,
                        Title = "Разминка 1-2-3-4",
                        Description = "Хроматика",
                        DurationMinutes = 4,
                        TargetItemIds = ["ex-finger-chromatic-1234"]
                    },
                    new PracticePlanBlock
                    {
                        OrderIndex = 2,
                        ModuleType = PracticeModuleType.Transitions,
                        Title = "Переход Am -> C",
                        Description = "Медленная смена",
                        DurationMinutes = 6,
                        TargetItemIds = ["Am", "C"]
                    }
                ]
            };
            db.PracticePlans.Add(plan);
            await db.SaveChangesAsync();

            // Verify Tuning JSON serializer fidelity
            var customTuning = Tuning.CreateCustom("drop-c", "Drop C", "Drop C", [36, 43, 48, 53, 57, 62]);
            var tuningJson = TuningJsonSerializer.SerializeTuning(customTuning);
            var restoredTuning = TuningJsonSerializer.DeserializeTuning(tuningJson);
            Assert.NotNull(restoredTuning);
            Assert.Equal("drop-c", restoredTuning!.Id);
            Assert.Equal([36, 43, 48, 53, 57, 62], restoredTuning.OpenStringMidiNotes);
        }

        await using (var verifyDb = fixture.CreateDbContext())
        {
            var fChord = await verifyDb.Chords.Include(c => c.Shapes).FirstAsync(c => c.Id == "F");
            var fFullBarre = fChord.Shapes.First(s => s.Id == "F-barre-1");
            Assert.Equal(6, fFullBarre.Positions.Count);
            Assert.Single(fFullBarre.Barres);
            Assert.Equal(1, fFullBarre.Barres[0].Fret);
            Assert.Equal(6, fFullBarre.Barres[0].StartString);
            Assert.Equal(1, fFullBarre.Barres[0].EndString);
            Assert.Equal(FingerNumber.Index, fFullBarre.Barres[0].Finger);

            var chromaticEx = await verifyDb.Exercises.FirstAsync(e => e.Id == "ex-finger-chromatic-1234");
            Assert.Equal(8, chromaticEx.Steps.Count);
            Assert.Equal(5, chromaticEx.Steps[0].Fret);
            Assert.True(chromaticEx.Steps[0].IsAccent);

            var theoryStage2 = await verifyDb.TheoryTopics.FirstAsync(t => t.Id == "theory-stage-2");
            Assert.Equal(3, theoryStage2.SupportedExerciseTypes.Count);
            Assert.Contains(TheoryExerciseType.PlaySingleNote, theoryStage2.SupportedExerciseTypes);

            var reloadedSettings = await verifyDb.UserSettings.FirstAsync();
            Assert.Equal(["Bm"], reloadedSettings.ExcludedChordIds);
            Assert.Equal(["Am", "C", "G"], reloadedSettings.PrioritizedChordIds);

            var reloadedPlan = await verifyDb.PracticePlans.FirstAsync();
            Assert.Equal(new DateOnly(2026, 11, 17), reloadedPlan.PlanDate);
            Assert.Equal(2, reloadedPlan.Blocks.Count);
            Assert.Equal(["Am", "C"], reloadedPlan.Blocks[1].TargetItemIds);
        }
    }

    [Fact]
    public async Task ShadowProperties_ShouldTrackSyncStateUpdatedAtAndIsSynced()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        await using (var db = await fixture.CreateInitializedDbContextAsync())
        {
            var userId = StorageDefaults.DefaultLocalUserId;
            var chordSkill = new ChordSkill
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ChordId = "Am",
                ShapeRecall = 0.5
            };
            db.ChordSkills.Add(chordSkill);
            await db.SaveChangesAsync();

            var entry = db.Entry(chordSkill);
            Assert.Equal(SyncState.Pending, entry.Property<SyncState>(StorageShadowProperties.SyncState).CurrentValue);
            Assert.False(entry.Property<bool>(StorageShadowProperties.IsSynced).CurrentValue);
            Assert.NotEqual(default, entry.Property<DateTimeOffset>(StorageShadowProperties.UpdatedAtUtc).CurrentValue);

            var device = await db.DeviceSettings.FirstAsync();
            Assert.Equal(SyncState.LocalOnly, db.Entry(device).Property<SyncState>(StorageShadowProperties.SyncState).CurrentValue);

            var seededChord = await db.Chords.FirstAsync(c => c.Id == "Am");
            Assert.Equal(SyncState.LocalOnly, db.Entry(seededChord).Property<SyncState>(StorageShadowProperties.SyncState).CurrentValue);

            // Mark chordSkill synced, then mutate it locally -> should transition back to Pending
            entry.Property<bool>(StorageShadowProperties.IsSynced).CurrentValue = true;
            entry.Property<SyncState>(StorageShadowProperties.SyncState).CurrentValue = SyncState.Synced;
            await db.SaveChangesAsync();
            Assert.Equal(SyncState.Synced, entry.Property<SyncState>(StorageShadowProperties.SyncState).CurrentValue);

            chordSkill.ShapeRecall = 0.75;
            await db.SaveChangesAsync();
            Assert.False(entry.Property<bool>(StorageShadowProperties.IsSynced).CurrentValue);
            Assert.Equal(SyncState.Pending, entry.Property<SyncState>(StorageShadowProperties.SyncState).CurrentValue);
        }
    }

    [Fact]
    public async Task EnsureInitializedAsync_WhenCustomUserAlreadyExists_ShouldSeedCatalogsAndPreserveExistingUser()
    {
        await using var fixture = new SqliteInMemoryTestFixture();
        var customUserId = Guid.NewGuid();

        await using (var db = fixture.CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261211000000_Baseline");
            await db.Database.ExecuteSqlRawAsync("DROP TABLE __EFMigrationsHistory");
            db.Users.Add(new User
            {
                Id = customUserId,
                DisplayName = "Custom Learner",
                CreatedAtUtc = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero),
                UpdatedAtUtc = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero)
            });
            await db.SaveChangesAsync();

            var initializer = new DatabaseInitializer(db);
            await initializer.EnsureInitializedAsync();

            Assert.Single(await db.Users.ToListAsync());
            var settings = await db.UserSettings.SingleAsync();
            var device = await db.DeviceSettings.SingleAsync();
            Assert.Equal(customUserId, settings.UserId);
            Assert.Equal(customUserId, device.UserId);
            Assert.Equal(35, await db.Chords.CountAsync());
        }
    }
}
