using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Server.Data;
using VoidGuitar.Storage.Repositories;
using VoidGuitar.Storage.Serialization;
using VoidGuitar.Storage.Sync;

namespace VoidGuitar.Storage.Tests;

public class SyncEndToEndTests
{
    private sealed class TestSyncServerFactory : WebApplicationFactory<Program>
    {
        private readonly string _serverDbPath;

        public TestSyncServerFactory(string serverDbPath)
        {
            _serverDbPath = serverDbPath;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DatabaseProvider"] = "Sqlite",
                    ["ConnectionStrings:Sqlite"] = $"Data Source={_serverDbPath}",
                    ["ConnectionStrings:Postgres"] = string.Empty
                });
            });
        }
    }

    private sealed class FailingOfflineSyncClient : ISyncClient
    {
        public Task<AuthResponse> RegisterAsync(AuthRegisterRequest request, CancellationToken cancellationToken = default) =>
            throw new HttpRequestException("Network unreachable");

        public Task<AuthResponse> LoginAsync(AuthLoginRequest request, CancellationToken cancellationToken = default) =>
            throw new HttpRequestException("Network unreachable");

        public Task<SyncPushResponse> PushAsync(SyncPushRequest request, string accessToken, CancellationToken cancellationToken = default) =>
            throw new HttpRequestException("Network unreachable");

        public Task<SyncPullResponse> PullAsync(long sinceCursorTicks, string accessToken, CancellationToken cancellationToken = default) =>
            throw new HttpRequestException("Network unreachable");
    }

    [Fact]
    public async Task MultiDeviceSync_OfflinePracticePushWithRetryAndPull_ShouldConvergeWithoutDuplicatesOrClobberingDeviceSettings()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "VoidGuitarSyncTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var serverDbPath = Path.Combine(tempDir, "server.db");

        try
        {
            await using var serverFactory = new TestSyncServerFactory(serverDbPath);
            using var httpClient = serverFactory.CreateClient();
            var syncClient = new HttpSyncClient(httpClient);

            // 1. Auth checks: unauthorized rejected, register succeeds, duplicate email -> 409, bad password -> 401
            var unauthResp = await httpClient.GetAsync("api/sync/pull?since=0");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

            var authA = await syncClient.RegisterAsync(new AuthRegisterRequest(
                "alice@voidguitar.test",
                "SecretPass123!",
                "Alice"));
            Assert.False(string.IsNullOrWhiteSpace(authA.AccessToken));

            var duplicateReg = await httpClient.PostAsJsonAsync(
                "api/auth/register",
                new AuthRegisterRequest("alice@voidguitar.test", "SecretPass123!", "Alice"),
                StorageJsonOptions.Default);
            Assert.Equal(HttpStatusCode.Conflict, duplicateReg.StatusCode);

            var badLogin = await httpClient.PostAsJsonAsync(
                "api/auth/login",
                new AuthLoginRequest("alice@voidguitar.test", "WrongPass"),
                StorageJsonOptions.Default);
            Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);

            var authB = await syncClient.LoginAsync(new AuthLoginRequest("alice@voidguitar.test", "SecretPass123!"));
            Assert.Equal(authA.UserId, authB.UserId);

            // 2. Setup Device A (Android Phone) and Device B (Windows PC) with independent local SQLite DBs
            await using var deviceAFixture = new SqliteInMemoryTestFixture();
            await using var deviceBFixture = new SqliteInMemoryTestFixture();

            await using var dbA = await deviceAFixture.CreateInitializedDbContextAsync();
            await using var dbB = await deviceBFixture.CreateInitializedDbContextAsync();

            var localUserId = StorageDefaults.DefaultLocalUserId;
            var baseTime = new DateTimeOffset(2026, 11, 17, 7, 0, 0, TimeSpan.Zero);

            var practiceA = new PracticeRepository(dbA);
            var songRepoA = new SongRepository(dbA);
            var chordRepoA = new ChordCatalogRepository(dbA);
            var settingsRepoA = new SettingsRepository(dbA);

            var practiceB = new PracticeRepository(dbB);
            var songRepoB = new SongRepository(dbB);
            var chordRepoB = new ChordCatalogRepository(dbB);
            var settingsRepoB = new SettingsRepository(dbB);

            // Configure distinct hardware DeviceSettings on Device A vs Device B
            var deviceSettingsA = await settingsRepoA.GetDeviceSettingsAsync(localUserId, "android-phone");
            deviceSettingsA.InputMode = AudioSourceMode.Microphone;
            deviceSettingsA.NoiseFloorDb = -52.0;
            deviceSettingsA.MeasuredLatencyMs = 41.0;
            await settingsRepoA.SaveDeviceSettingsAsync(deviceSettingsA);

            var deviceSettingsB = await settingsRepoB.GetDeviceSettingsAsync(localUserId, "windows-pc");
            deviceSettingsB.InputMode = AudioSourceMode.AudioInterface;
            deviceSettingsB.NoiseFloorDb = -70.0;
            deviceSettingsB.MeasuredLatencyMs = 11.0;
            await settingsRepoB.SaveDeviceSettingsAsync(deviceSettingsB);

            // 3. Device A practices OFFLINE (settings, custom tuning, song + section, and attempts)
            var settingsA = await settingsRepoA.GetUserSettingsAsync(localUserId);
            settingsA.Theme = ThemePreference.Dark;
            settingsA.DailyGoalMinutes = 35;
            settingsA.DefaultVerificationMode = ChordVerificationMode.Strict;
            await settingsRepoA.SaveUserSettingsAsync(settingsA);

            await settingsRepoA.SaveCustomTuningAsync(localUserId, Tuning.CreateCustom(
                "drop-b", "Drop B", "Drop B", [35, 42, 47, 52, 56, 61]));

            Guid focusId = Guid.NewGuid();
            var songA = await songRepoA.UpsertSongAsync(new Song
            {
                Repertoire = new RepertoireEntry("Wish You Were Here", DateTimeOffset.UnixEpoch, new(3), focusId),
                Id = Guid.NewGuid(),
                UserId = localUserId,
                Title = "Wish You Were Here",
                Artist = "Pink Floyd",
                OriginalBpm = 60,
                CurrentPracticeBpm = 48,
                ChordSymbols = ["Em7", "G", "A7sus4", "C", "D"],
                Files =
                [
                    new SongFile
                    {
                        Id = Guid.NewGuid(),
                        FileName = "wywh.gp5",
                        FileExtension = ".gp5",
                        StoragePath = "tabs/wywh.gp5",
                        TotalBars = 64,
                        TrackCount = 4
                    }
                ],
                Sections =
                [
                    new SongSection
                    {
                        Id = focusId,
                        Name = "Acoustic Intro",
                        Kind = SongSectionKind.Intro,
                        StartBar = 1,
                        EndBar = 16,
                        CurrentBpm = 48,
                        TargetBpm = 60,
                        ChordSymbols = ["Em7", "G"]
                    }
                ]
            });

            PracticePlan plan = new()
            {
                UserId = localUserId,
                Blocks = [new PracticePlanBlock { Title = "Practice" }]
            };
            await practiceA.SavePlanAsync(plan);
            PracticeSession session = new()
            {
                Id = Guid.NewGuid(),
                UserId = localUserId,
                PracticePlanId = plan.Id,
                ActiveDurationSeconds = 314
            };
            dbA.PracticeSessions.Add(session);
            await dbA.SaveChangesAsync();

            var offlineAttempts = new List<PracticeAttempt>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    UserId = localUserId,
                    ModuleType = PracticeModuleType.Chords,
                    SubMode = nameof(ChordTrainerMode.NameToChord),
                    TargetChordId = "Am",
                    Outcome = AttemptOutcome.Correct,
                    VerificationMethod = VerificationMethod.AudioVerified,
                    ResponseTimeMs = 1050,
                    CreatedAtUtc = baseTime
                },
                new()
                {
                    Id = Guid.NewGuid(),
                    UserId = localUserId,
                    ModuleType = PracticeModuleType.Transitions,
                    FromChordId = "Em7",
                    ToChordId = "G",
                    Outcome = AttemptOutcome.Correct,
                    VerificationMethod = VerificationMethod.AudioVerified,
                    TransitionTimeMs = 740,
                    Bpm = 60,
                    CreatedAtUtc = baseTime.AddSeconds(15)
                },
                new()
                {
                    Id = Guid.NewGuid(),
                    UserId = localUserId,
                    ModuleType = PracticeModuleType.Transitions,
                    FromChordId = "G",
                    ToChordId = "Em7",
                    Outcome = AttemptOutcome.Correct,
                    VerificationMethod = VerificationMethod.AudioVerified,
                    TransitionTimeMs = 920,
                    Bpm = 60,
                    CreatedAtUtc = baseTime.AddSeconds(30)
                },
                new()
                {
                    Id = Guid.NewGuid(),
                    UserId = localUserId,
                    ModuleType = PracticeModuleType.Songs,
                    SongId = songA.Id,
                    Outcome = AttemptOutcome.Correct,
                    VerificationMethod = VerificationMethod.ManualConfirmation,
                    ResponseTimeMs = 90_000,
                    Bpm = 48,
                    CreatedAtUtc = baseTime.AddMinutes(1)
                }
            };
            await practiceA.RecordAttemptsBatchAsync(offlineAttempts);

            // Offline sync check -> defers cleanly and preserves unsynced queue
            var offlineAgentA = new SyncAgentService(
                dbA, practiceA, songRepoA, chordRepoA, settingsRepoA, new FailingOfflineSyncClient());
            var deferredResult = await offlineAgentA.SynchronizeAsync(localUserId, authA.AccessToken, "android-phone");
            Assert.False(deferredResult.Succeeded);
            Assert.True(deferredResult.DeferredOffline);
            Assert.Equal(4, (await practiceA.GetUnsyncedAttemptsAsync(localUserId)).Count);

            // 4. Device A comes online and pushes; simulate duplicate retry of the same batch against server!
            var retryBatchResponse1 = await syncClient.PushAsync(new SyncPushRequest
            {
                Attempts = offlineAttempts.Take(2).ToList()
            }, authA.AccessToken);
            var retryBatchResponse2 = await syncClient.PushAsync(new SyncPushRequest
            {
                Attempts = offlineAttempts.Take(2).ToList() // Exact same batch retried!
            }, authA.AccessToken);

            Assert.Equal(2, retryBatchResponse1.AcceptedAttemptsCount);
            Assert.Equal(0, retryBatchResponse2.AcceptedAttemptsCount);
            Assert.Equal(2, retryBatchResponse2.DuplicateAttemptsIgnoredCount);

            var onlineAgentA = new SyncAgentService(
                dbA, practiceA, songRepoA, chordRepoA, settingsRepoA, syncClient);
            var syncResultA = await onlineAgentA.SynchronizeAsync(localUserId, authA.AccessToken, "android-phone");
            Assert.True(syncResultA.Succeeded);
            Assert.False(syncResultA.DeferredOffline);
            Assert.Empty(await practiceA.GetUnsyncedAttemptsAsync(localUserId));

            // 5. Device B syncs -> pulls Device A's attempts, song/sections, UserSettings, custom tuning
            var onlineAgentB = new SyncAgentService(
                dbB, practiceB, songRepoB, chordRepoB, settingsRepoB, syncClient);
            var syncResultB = await onlineAgentB.SynchronizeAsync(localUserId, authB.AccessToken, "windows-pc");

            Assert.True(syncResultB.Succeeded);
            Assert.Equal(4, syncResultB.PulledAttemptsCount);
            Assert.Equal(1, syncResultB.PulledSongsCount);

            // Subsequent pull on Device B returns zero changes (cursor advanced cleanly)
            var secondPullB = await onlineAgentB.SynchronizeAsync(localUserId, authB.AccessToken, "windows-pc");
            Assert.True(secondPullB.Succeeded);
            Assert.Equal(0, secondPullB.PulledAttemptsCount);
            Assert.Equal(0, secondPullB.PulledSongsCount);

            // Verify Device A & Device B have identical stats, songs, and settings with zero duplicates
            var attemptsA = await practiceA.GetAttemptsAsync(localUserId);
            var attemptsB = await practiceB.GetAttemptsAsync(localUserId);
            Assert.Equal(4, attemptsA.Count);
            Assert.Equal(4, attemptsB.Count);
            Assert.Equal(attemptsA.Select(a => a.Id).OrderBy(x => x), attemptsB.Select(a => a.Id).OrderBy(x => x));

            var amA = await chordRepoA.GetSkillAsync(localUserId, "Am");
            var amB = await chordRepoB.GetSkillAsync(localUserId, "Am");
            Assert.Equal(amA!.ShapeRecall, amB!.ShapeRecall, 9);
            Assert.Equal(amA.AudioExecution, amB.AudioExecution, 9);

            var emToGA = await chordRepoA.GetTransitionSkillAsync(localUserId, "Em7", "G");
            var emToGB = await chordRepoB.GetTransitionSkillAsync(localUserId, "Em7", "G");
            var gToEmA = await chordRepoA.GetTransitionSkillAsync(localUserId, "G", "Em7");
            var gToEmB = await chordRepoB.GetTransitionSkillAsync(localUserId, "G", "Em7");
            Assert.Equal(emToGA!.MedianTransitionTimeMs, emToGB!.MedianTransitionTimeMs, 9);
            Assert.Equal(gToEmA!.MedianTransitionTimeMs, gToEmB!.MedianTransitionTimeMs, 9);
            Assert.NotEqual(emToGB.MedianTransitionTimeMs, gToEmB.MedianTransitionTimeMs);

            var songB = await songRepoB.GetByIdAsync(songA.Id);
            Assert.NotNull(songB);
            Assert.Equal(songA.Repertoire, songB.Repertoire);
            Assert.Equal(3, songB.Repertoire?.Progress.Completed);
            Assert.Equal(songB.Sections.Single().Id, songB.Repertoire?.SectionId);
            Assert.Single(songB!.Files);
            Assert.Single(songB.Sections);
            Assert.Equal(songA.UpdatedAtUtc, songB.UpdatedAtUtc);
            Assert.Equal(session.ActiveDurationSeconds, (await dbB.PracticeSessions.SingleAsync()).ActiveDurationSeconds);
            Assert.Equal(plan.Id, (await dbB.PracticePlans.SingleAsync()).Id);
            Assert.NotNull((await dbB.Users.SingleAsync()).LastSyncedAtUtc);
            Assert.NotNull(amB.NextReviewAtUtc);
            Assert.Equal(amA.NextReviewAtUtc, amB.NextReviewAtUtc);

            var songProgressA = await songRepoA.GetProgressAsync(localUserId, songA.Id);
            var songProgressB = await songRepoB.GetProgressAsync(localUserId, songA.Id);
            Assert.Equal(songProgressA!.BestTempoPercent, songProgressB!.BestTempoPercent);
            Assert.Equal(songProgressA.TotalPracticeSeconds, songProgressB.TotalPracticeSeconds);

            var pulledSettingsB = await settingsRepoB.GetUserSettingsAsync(localUserId);
            Assert.Equal(ThemePreference.Dark, pulledSettingsB.Theme);
            Assert.Equal(35, pulledSettingsB.DailyGoalMinutes);
            Assert.Equal(ChordVerificationMode.Strict, pulledSettingsB.DefaultVerificationMode);

            var pulledTuningsB = await settingsRepoB.GetCustomTuningsAsync(localUserId);
            Assert.Single(pulledTuningsB);
            Assert.Equal("drop-b", pulledTuningsB[0].Id);

            // CRITICAL Spec 15.2 invariant: Device B's hardware-local DeviceSettings was NEVER overwritten!
            var deviceBAfter = await settingsRepoB.GetDeviceSettingsAsync(localUserId, "windows-pc");
            Assert.Equal(AudioSourceMode.AudioInterface, deviceBAfter.InputMode);
            Assert.Equal(-70.0, deviceBAfter.NoiseFloorDb);
            Assert.Equal(11.0, deviceBAfter.MeasuredLatencyMs);

            // 6. Device B practices offline with an earlier timestamp than Device A's last sync, pushes, and Device A pulls!
            await practiceB.RecordAttemptAsync(new PracticeAttempt
            {
                Id = Guid.NewGuid(),
                UserId = localUserId,
                ModuleType = PracticeModuleType.Chords,
                SubMode = nameof(ChordTrainerMode.NameToChord),
                TargetChordId = "Am",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                ResponseTimeMs = 880,
                CreatedAtUtc = baseTime.AddSeconds(5) // Earlier client timestamp than Device A's latest attempt!
            });

            var pushFromB = await onlineAgentB.SynchronizeAsync(localUserId, authB.AccessToken, "windows-pc");
            Assert.True(pushFromB.Succeeded);
            Assert.Equal(1, pushFromB.PushedAttemptsCount);

            var pullOnA = await onlineAgentA.SynchronizeAsync(localUserId, authA.AccessToken, "android-phone");
            Assert.True(pullOnA.Succeeded);
            Assert.Equal(1, pullOnA.PulledAttemptsCount);

            var finalAmA = await chordRepoA.GetSkillAsync(localUserId, "Am");
            var finalAmB = await chordRepoB.GetSkillAsync(localUserId, "Am");
            Assert.Equal(2, finalAmA!.TotalAttempts);
            Assert.Equal(2, finalAmB!.TotalAttempts);
            Assert.Equal(finalAmA.ShapeRecall, finalAmB.ShapeRecall, 9);
            Assert.Equal(finalAmA.AverageResponseTimeMs, finalAmB.AverageResponseTimeMs, 9);

            Assert.True(await songRepoB.DeleteSongAsync(songA.Id));
            Assert.True((await onlineAgentB.SynchronizeAsync(localUserId, authB.AccessToken, "windows-pc")).Succeeded);
            Assert.True((await onlineAgentA.SynchronizeAsync(localUserId, authA.AccessToken, "android-phone")).Succeeded);
            Assert.Null(await songRepoA.GetByIdAsync(songA.Id));
            Assert.Empty(await dbA.DeletedSongs.ToListAsync());
            Assert.Empty(await dbB.DeletedSongs.ToListAsync());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch
                {
                    // Test host background pool release
                }
            }
        }
    }

    [Fact]
    public async Task Server_RejectsInvalidCredentialsAndOversizedBatchesAndRevokesSessionsAsync()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        try
        {
            await using TestSyncServerFactory factory = new(path);
            using HttpClient client = factory.CreateClient();
            HttpSyncClient sync = new(client);
            const string EMAIL = "tester@example.org";
            const string PASSWORD = "Test-Password-123";
            using HttpResponseMessage invalid = await client.PostAsJsonAsync("api/auth/register",
                new AuthRegisterRequest("not-an-email", PASSWORD, "Tester"));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            using HttpResponseMessage weak = await client.PostAsJsonAsync("api/auth/register",
                new AuthRegisterRequest(EMAIL, "123456", "Tester"));
            Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

            AuthResponse auth = await sync.RegisterAsync(new AuthRegisterRequest(EMAIL, PASSWORD, "Tester"));
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", auth.AccessToken);
            SyncPushRequest oversized = new()
            {
                Attempts = Enumerable.Range(0, SyncPushRequest.BATCH_SIZE + 1).Select(_ => new PracticeAttempt()).ToList()
            };
            using HttpResponseMessage rejected = await client.PostAsJsonAsync("api/sync/push", oversized);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            await using SqliteInMemoryTestFixture fixture = new();
            await using VoidGuitarDbContext db = await fixture.CreateInitializedDbContextAsync();
            Guid userId = StorageDefaults.DefaultLocalUserId;
            PracticeRepository repository = new(db);
            int batchLength = SyncPushRequest.BATCH_SIZE + 1;
            await repository.RecordAttemptsBatchAsync(Enumerable.Range(0, batchLength).Select(index => new PracticeAttempt
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ModuleType = PracticeModuleType.Chords,
                TargetChordId = "Am",
                Outcome = AttemptOutcome.Correct,
                CreatedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(index)
            }));
            SyncAgentService agent = new(db, repository, new SongRepository(db), new ChordCatalogRepository(db),
                new SettingsRepository(db), sync);
            SyncResult synced = await agent.SynchronizeAsync(userId, auth.AccessToken);
            Assert.Equal(batchLength, synced.PushedAttemptsCount);
            Assert.Empty(await repository.GetUnsyncedAttemptsAsync(userId));
            SyncPullResponse all = await sync.PullAsync(0, auth.AccessToken);
            Assert.Equal(batchLength, all.Attempts.Count);
            Assert.Equal(batchLength, Assert.Single(all.Aggregates.ChordSkills).TotalAttempts);
            Assert.Equal(all.CursorTicks, synced.NewCursorTicks);

            using HttpResponseMessage refresh = await client.PostAsync("api/auth/refresh", null);
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
            using HttpResponseMessage revoke = await client.PostAsync("api/auth/revoke", null);
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
            using HttpResponseMessage expired = await client.GetAsync("api/sync/pull");
            Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);

            AuthResponse replacement = await sync.LoginAsync(new AuthLoginRequest(EMAIL, PASSWORD));
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", replacement.AccessToken);
            using HttpResponseMessage deleted = await client.DeleteAsync("api/account");
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
            using HttpResponseMessage missing = await client.GetAsync("api/sync/pull");
            Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public void VoidGuitarServerDbContext_ShouldBuildModelForPostgresProvider()
    {
        var options = new DbContextOptionsBuilder<VoidGuitarServerDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=voidguitar_test;Username=postgres;Password=postgres")
            .Options;

        using var db = new VoidGuitarServerDbContext(options);
        Assert.NotNull(db.Model.FindEntityType(typeof(ServerUserAccount)));
        Assert.NotNull(db.Model.FindEntityType(typeof(PracticeAttempt)));
        Assert.Null(db.Model.FindEntityType(typeof(DeviceSettings)));
        Assert.Equal("timestamp with time zone", db.Model.FindEntityType(typeof(PracticeAttempt))!
            .FindProperty(nameof(PracticeAttempt.CreatedAtUtc))!.GetColumnType());
        string script = db.GetService<IMigrator>().GenerateScript();
        Assert.Contains("TYPE timestamptz", script);
        Assert.Contains("bytea", script);
    }
}
