using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using VoidGuitar.Core.Entities;
using VoidGuitar.Storage.Repositories;
using VoidGuitar.Storage.Serialization;

namespace VoidGuitar.Storage.Sync;

public sealed class SyncAgentService : ISyncAgentService
{
    private readonly VoidGuitarDbContext _dbContext;
    private readonly IPracticeRepository _practiceRepository;
    private readonly ISongRepository _songRepository;
    private readonly IChordCatalogRepository _chordCatalogRepository;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ISyncClient? _syncClient;

    public SyncAgentService(
        VoidGuitarDbContext dbContext,
        IPracticeRepository practiceRepository,
        ISongRepository songRepository,
        IChordCatalogRepository chordCatalogRepository,
        ISettingsRepository settingsRepository,
        ISyncClient? syncClient = null)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _practiceRepository = practiceRepository ?? throw new ArgumentNullException(nameof(practiceRepository));
        _songRepository = songRepository ?? throw new ArgumentNullException(nameof(songRepository));
        _chordCatalogRepository = chordCatalogRepository ?? throw new ArgumentNullException(nameof(chordCatalogRepository));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _syncClient = syncClient;
    }

    public async Task<SyncResult> SynchronizeAsync(
        Guid localUserId,
        string? accessToken,
        string? deviceId = null,
        CancellationToken cancellationToken = default)
    {
        var currentCursor = await GetLastPullCursorAsync(localUserId, deviceId, cancellationToken);

        if (_syncClient is null || string.IsNullOrWhiteSpace(accessToken))
        {
            return new SyncResult(
                Succeeded: false,
                DeferredOffline: true,
                PushedAttemptsCount: 0,
                PulledAttemptsCount: 0,
                PulledSongsCount: 0,
                NewCursorTicks: currentCursor,
                ErrorMessage: "Sync deferred: offline or unauthenticated.");
        }

        try
        {
            var pushedAttempts = await PushPendingChangesAsync(localUserId, accessToken, cancellationToken);
            var (pulledAttempts, pulledSongs, newCursor) =
                await PullRemoteChangesAsync(localUserId, accessToken, deviceId, currentCursor, cancellationToken);

            return new SyncResult(
                Succeeded: true,
                DeferredOffline: false,
                PushedAttemptsCount: pushedAttempts,
                PulledAttemptsCount: pulledAttempts,
                PulledSongsCount: pulledSongs,
                NewCursorTicks: newCursor);
        }
        catch (Exception ex) when (IsTransientOfflineException(ex, cancellationToken))
        {
            return new SyncResult(
                Succeeded: false,
                DeferredOffline: true,
                PushedAttemptsCount: 0,
                PulledAttemptsCount: 0,
                PulledSongsCount: 0,
                NewCursorTicks: currentCursor,
                ErrorMessage: ex.Message);
        }
    }

    private async Task<int> PushPendingChangesAsync(
        Guid localUserId,
        string accessToken,
        CancellationToken cancellationToken)
    {
        var unsyncedAttempts = await _dbContext.PracticeAttempts
            .AsNoTracking()
            .Where(a => a.UserId == localUserId && !a.IsSynced)
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var unsyncedSongs = await _dbContext.Songs
            .AsNoTracking()
            .Include(s => s.Files)
            .Include(s => s.Sections)
            .Where(s => s.UserId == localUserId && !EF.Property<bool>(s, StorageShadowProperties.IsSynced))
            .ToListAsync(cancellationToken);

        var pendingUserSettings = await _dbContext.UserSettings
            .AsNoTracking()
            .Where(s => s.UserId == localUserId && !EF.Property<bool>(s, StorageShadowProperties.IsSynced))
            .FirstOrDefaultAsync(cancellationToken);

        var customTunings = pendingUserSettings is not null
            ? (await _settingsRepository.GetCustomTuningsAsync(localUserId, cancellationToken)).ToList()
            : null;

        var pendingCustomChords = await _dbContext.Chords
            .AsNoTracking()
            .Include(c => c.Shapes)
            .Where(c => c.IsCustom && !EF.Property<bool>(c, StorageShadowProperties.IsSynced))
            .ToListAsync(cancellationToken);

        if (unsyncedAttempts.Count == 0 &&
            unsyncedSongs.Count == 0 &&
            pendingUserSettings is null &&
            pendingCustomChords.Count == 0)
        {
            return 0;
        }

        var request = new SyncPushRequest
        {
            Attempts = unsyncedAttempts,
            Songs = unsyncedSongs,
            UserSettings = pendingUserSettings,
            CustomTunings = customTunings,
            CustomChords = pendingCustomChords
        };

        await _syncClient!.PushAsync(request, accessToken, cancellationToken);

        if (unsyncedAttempts.Count > 0)
        {
            await _practiceRepository.MarkAttemptsSyncedAsync(
                unsyncedAttempts.Select(a => a.Id),
                DateTimeOffset.UtcNow,
                cancellationToken);
        }

        if (unsyncedSongs.Count > 0)
        {
            var songIds = unsyncedSongs.Select(s => s.Id).ToHashSet();
            var trackedSongs = await _dbContext.Songs.Where(s => songIds.Contains(s.Id)).ToListAsync(cancellationToken);
            foreach (var song in trackedSongs)
            {
                MarkEntitySynced(song);
            }
        }

        if (pendingUserSettings is not null)
        {
            var trackedSettings = await _dbContext.UserSettings
                .FirstOrDefaultAsync(s => s.UserId == localUserId, cancellationToken);
            if (trackedSettings is not null)
            {
                MarkEntitySynced(trackedSettings);
            }
        }

        if (pendingCustomChords.Count > 0)
        {
            var chordIds = pendingCustomChords.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            var trackedChords = await _dbContext.Chords.Where(c => chordIds.Contains(c.Id)).ToListAsync(cancellationToken);
            foreach (var chord in trackedChords)
            {
                MarkEntitySynced(chord);
            }
        }

        if (_dbContext.ChangeTracker.HasChanges())
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return unsyncedAttempts.Count;
    }

    private async Task<(int PulledAttemptsCount, int PulledSongsCount, long NewCursorTicks)> PullRemoteChangesAsync(
        Guid localUserId,
        string accessToken,
        string? deviceId,
        long currentCursor,
        CancellationToken cancellationToken)
    {
        var pull = await _syncClient!.PullAsync(currentCursor, accessToken, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        foreach (var chord in pull.CustomChords)
        {
            await _chordCatalogRepository.UpsertCustomChordAsync(new Chord
            {
                Id = chord.Id,
                Symbol = chord.Symbol,
                RussianName = chord.RussianName,
                EnglishName = chord.EnglishName,
                Type = chord.Type,
                RootNote = chord.RootNote,
                Notes = [.. chord.Notes],
                IntervalFormula = [.. chord.IntervalFormula],
                Difficulty = chord.Difficulty,
                IsCustom = true,
                SortOrder = chord.SortOrder,
                Shapes = chord.Shapes.Select(s => new ChordShape
                {
                    Id = s.Id,
                    ChordId = chord.Id,
                    Name = s.Name,
                    VariantIndex = s.VariantIndex,
                    StartingFret = s.StartingFret,
                    IsBarre = s.IsBarre,
                    Difficulty = s.Difficulty,
                    Positions = [.. s.Positions],
                    Barres = [.. s.Barres]
                }).ToList()
            }, cancellationToken);

            var trackedChord = await _dbContext.Chords.FirstOrDefaultAsync(c => c.Id == chord.Id, cancellationToken);
            if (trackedChord is not null)
            {
                MarkEntitySynced(trackedChord);
            }
        }

        var pulledSongsCount = 0;
        foreach (var song in pull.Songs)
        {
            await _songRepository.UpsertSongAsync(new Song
            {
                Id = song.Id,
                UserId = localUserId,
                Title = song.Title,
                Artist = song.Artist,
                Genre = song.Genre,
                CoverImagePath = song.CoverImagePath,
                OriginalBpm = song.OriginalBpm,
                CurrentPracticeBpm = song.CurrentPracticeBpm,
                TuningId = song.TuningId,
                CapoFret = song.CapoFret,
                Difficulty = song.Difficulty,
                Status = song.Status,
                ChordSymbols = [.. song.ChordSymbols],
                Notes = song.Notes,
                ExternalUrl = song.ExternalUrl,
                IsBuiltInDemo = song.IsBuiltInDemo,
                CreatedAtUtc = song.CreatedAtUtc,
                UpdatedAtUtc = song.UpdatedAtUtc,
                Files = song.Files.Select(f => new SongFile
                {
                    Id = f.Id,
                    SongId = song.Id,
                    FileName = f.FileName,
                    FileExtension = f.FileExtension,
                    StoragePath = f.StoragePath,
                    FileSizeBytes = f.FileSizeBytes,
                    ContentHashSha256 = f.ContentHashSha256,
                    DetectedTempoBpm = f.DetectedTempoBpm,
                    DetectedTimeSignature = f.DetectedTimeSignature,
                    TotalBars = f.TotalBars,
                    TrackCount = f.TrackCount,
                    ImportedAtUtc = f.ImportedAtUtc
                }).ToList(),
                Sections = song.Sections.Select(sec => new SongSection
                {
                    Id = sec.Id,
                    SongId = song.Id,
                    Name = sec.Name,
                    Kind = sec.Kind,
                    StartBar = sec.StartBar,
                    EndBar = sec.EndBar,
                    CurrentBpm = sec.CurrentBpm,
                    TargetBpm = sec.TargetBpm,
                    MasteryScore = sec.MasteryScore,
                    ChordSymbols = [.. sec.ChordSymbols],
                    LastPracticedAtUtc = sec.LastPracticedAtUtc
                }).ToList()
            }, cancellationToken);

            var trackedSong = await _dbContext.Songs.FirstOrDefaultAsync(s => s.Id == song.Id, cancellationToken);
            if (trackedSong is not null)
            {
                MarkEntitySynced(trackedSong);
            }
            pulledSongsCount++;
        }

        foreach (var deletedSongId in pull.DeletedSongIds)
        {
            await _songRepository.DeleteSongAsync(deletedSongId, cancellationToken);
        }

        if (pull.UserSettings is not null)
        {
            var localSettings = await _dbContext.UserSettings
                .FirstOrDefaultAsync(s => s.UserId == localUserId, cancellationToken);

            if (localSettings is null || pull.UserSettings.UpdatedAtUtc >= localSettings.UpdatedAtUtc)
            {
                if (localSettings is null)
                {
                    localSettings = new UserSettings
                    {
                        Id = pull.UserSettings.Id == Guid.Empty ? Guid.NewGuid() : pull.UserSettings.Id,
                        UserId = localUserId
                    };
                    _dbContext.UserSettings.Add(localSettings);
                }

                localSettings.Theme = pull.UserSettings.Theme;
                localSettings.GuitarType = pull.UserSettings.GuitarType;
                localSettings.ActiveTuningId = pull.UserSettings.ActiveTuningId;
                localSettings.CapoFret = pull.UserSettings.CapoFret;
                localSettings.DiagramOrientation = pull.UserSettings.DiagramOrientation;
                localSettings.ShowNoteNamesInDiagrams = pull.UserSettings.ShowNoteNamesInDiagrams;
                localSettings.DailyGoalMinutes = pull.UserSettings.DailyGoalMinutes;
                localSettings.AdaptiveModeEnabled = pull.UserSettings.AdaptiveModeEnabled;
                localSettings.AutoAdjustBpmInTransitions = pull.UserSettings.AutoAdjustBpmInTransitions;
                localSettings.DefaultVerificationMode = pull.UserSettings.DefaultVerificationMode;
                localSettings.DefaultTargetBpm = pull.UserSettings.DefaultTargetBpm;
                localSettings.ExcludedChordIds = [.. pull.UserSettings.ExcludedChordIds];
                localSettings.PrioritizedChordIds = [.. pull.UserSettings.PrioritizedChordIds];
                localSettings.UpdatedAtUtc = pull.UserSettings.UpdatedAtUtc;

                if (pull.CustomTunings.Count > 0)
                {
                    _dbContext.Entry(localSettings)
                        .Property<string?>(StorageShadowProperties.CustomTuningsJson)
                        .CurrentValue = TuningJsonSerializer.SerializeTuningList(pull.CustomTunings);
                }

                MarkEntitySynced(localSettings);
            }
        }

        // Process attempts AFTER Songs & CustomChords so Song.OriginalBpm is available for SongProgress recalculation
        var pulledAttemptsCount = 0;
        if (pull.Attempts.Count > 0)
        {
            var incomingAttempts = pull.Attempts.Select(a => new PracticeAttempt
            {
                Id = a.Id,
                UserId = localUserId,
                PracticeSessionId = a.PracticeSessionId,
                ModuleType = a.ModuleType,
                SubMode = a.SubMode,
                TargetChordId = a.TargetChordId,
                FromChordId = a.FromChordId,
                ToChordId = a.ToChordId,
                TheoryTopicId = a.TheoryTopicId,
                ExerciseId = a.ExerciseId,
                SongId = a.SongId,
                SongSectionId = a.SongSectionId,
                Outcome = a.Outcome,
                VerificationMethod = a.VerificationMethod,
                HintsUsed = a.HintsUsed,
                ResponseTimeMs = a.ResponseTimeMs,
                TransitionTimeMs = a.TransitionTimeMs,
                Bpm = a.Bpm,
                RhythmOffsetMs = a.RhythmOffsetMs,
                AudioConfidence = a.AudioConfidence,
                DetailsJson = a.DetailsJson,
                CreatedAtUtc = a.CreatedAtUtc,
                IsSynced = true,
                SyncedAtUtc = a.SyncedAtUtc ?? now
            }).ToList();

            pulledAttemptsCount = await _practiceRepository.RecordAttemptsBatchAsync(incomingAttempts, cancellationToken);
            if (pulledAttemptsCount > 0)
            {
                await _practiceRepository.RecalculateAggregatesAsync(localUserId, cancellationToken);
            }
        }

        // Apply server SRS metadata for skills when total attempt counts match (without overwriting DeviceSettings!)
        await MergeServerSrsFieldsAsync(localUserId, pull.Aggregates, cancellationToken);

        var newCursor = Math.Max(currentCursor, pull.CursorTicks);
        await SetLastPullCursorAsync(localUserId, deviceId, newCursor, cancellationToken);

        if (_dbContext.ChangeTracker.HasChanges())
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return (pulledAttemptsCount, pulledSongsCount, newCursor);
    }

    private async Task MergeServerSrsFieldsAsync(
        Guid localUserId,
        SyncAggregatesSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        foreach (var serverChord in snapshot.ChordSkills)
        {
            var local = await _dbContext.ChordSkills
                .FirstOrDefaultAsync(s => s.UserId == localUserId && s.ChordId == serverChord.ChordId, cancellationToken);
            if (local is not null && local.TotalAttempts == serverChord.TotalAttempts)
            {
                local.RepetitionStage = serverChord.RepetitionStage;
                local.EaseFactor = serverChord.EaseFactor;
                local.IntervalDays = serverChord.IntervalDays;
                local.NextReviewAtUtc = serverChord.NextReviewAtUtc;
                local.IsExcluded = serverChord.IsExcluded;
                local.ManualPriority = serverChord.ManualPriority;
                MarkEntitySynced(local);
            }
        }
    }

    private async Task<long> GetLastPullCursorAsync(
        Guid localUserId,
        string? deviceId,
        CancellationToken cancellationToken)
    {
        var resolvedDeviceId = string.IsNullOrWhiteSpace(deviceId)
            ? StorageDefaults.DefaultLocalDeviceId
            : deviceId.Trim();

        return await _dbContext.DeviceSettings
            .AsNoTracking()
            .Where(d => d.UserId == localUserId && d.DeviceId == resolvedDeviceId)
            .Select(d => EF.Property<long>(d, StorageShadowProperties.LastPullCursorTicks))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task SetLastPullCursorAsync(
        Guid localUserId,
        string? deviceId,
        long cursorTicks,
        CancellationToken cancellationToken)
    {
        var resolvedDeviceId = string.IsNullOrWhiteSpace(deviceId)
            ? StorageDefaults.DefaultLocalDeviceId
            : deviceId.Trim();

        var device = await _dbContext.DeviceSettings
            .FirstOrDefaultAsync(d => d.UserId == localUserId && d.DeviceId == resolvedDeviceId, cancellationToken);

        if (device is null)
        {
            device = await _settingsRepository.GetDeviceSettingsAsync(localUserId, resolvedDeviceId, cancellationToken);
            device = await _dbContext.DeviceSettings
                .FirstAsync(d => d.UserId == localUserId && d.DeviceId == resolvedDeviceId, cancellationToken);
        }

        _dbContext.Entry(device).Property<long>(StorageShadowProperties.LastPullCursorTicks).CurrentValue = cursorTicks;
    }

    private void MarkEntitySynced(object entity)
    {
        var entry = _dbContext.Entry(entity);
        entry.Property(StorageShadowProperties.IsSynced).CurrentValue = true;
        entry.Property(StorageShadowProperties.SyncState).CurrentValue = SyncState.Synced;
    }

    private static bool IsTransientOfflineException(Exception ex, CancellationToken callerToken)
    {
        if (callerToken.IsCancellationRequested)
        {
            return false;
        }

        return ex is HttpRequestException { StatusCode: null }
            or TaskCanceledException
            or SocketException;
    }
}
