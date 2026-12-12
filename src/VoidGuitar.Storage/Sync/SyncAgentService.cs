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
            (int pushedAttempts, long pullCursor) = await PushPendingChangesAsync(
                localUserId, accessToken, currentCursor, cancellationToken);
            var (pulledAttempts, pulledSongs, newCursor) =
                await PullRemoteChangesAsync(localUserId, accessToken, deviceId, pullCursor, cancellationToken);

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

    private async Task<(int Count, long Cursor)> PushPendingChangesAsync(
        Guid localUserId,
        string accessToken,
        long cursor,
        CancellationToken cancellationToken)
    {
        int count = 0;
        SyncPushRequest request;
        int remainingSongs = await _dbContext.Songs.CountAsync(s => s.UserId == localUserId &&
            !EF.Property<bool>(s, StorageShadowProperties.IsSynced), cancellationToken);
        do
        {
            request = await ReadBatchAsync(localUserId, cancellationToken);
            if (request.Attempts.Count == 0 && request.Songs.Count == 0 && request.DeletedSongIds.Count == 0 &&
                request.UserSettings is null && request.CustomChords.Count == 0 && request.PracticeChanges.Count == 0)
            {
                break;
            }

            SyncPushResponse response = await _syncClient!.PushAsync(request, accessToken, cancellationToken);
            // A gap belongs to a different device and must be pulled before advancing past our own writes.
            if (response.PreviousCursorTicks == cursor)
            {
                cursor = response.ServerCursorTicks;
            }

            await _practiceRepository.MarkAttemptsSyncedAsync(
                request.Attempts.Select(a => a.Id), DateTimeOffset.UtcNow, cancellationToken);
            count += request.Attempts.Count;

            remainingSongs -= request.Songs.Count;
            foreach (Song song in request.Songs)
            {
                await AcknowledgeAsync(_dbContext.Songs.Where(s => s.Id == song.Id), song.UpdatedAtUtc, cancellationToken);
            }
            if (request.UserSettings is UserSettings settings)
            {
                await AcknowledgeAsync(_dbContext.UserSettings.Where(s => s.UserId == localUserId), settings.UpdatedAtUtc, cancellationToken);
            }
            foreach (PracticeChange change in request.PracticeChanges)
            {
                if (change.Session is not null)
                {
                    await AcknowledgeAsync(_dbContext.PracticeSessions.Where(s => s.Id == change.Id), change.UpdatedAtUtc, cancellationToken);
                }
                else
                {
                    await AcknowledgeAsync(_dbContext.PracticePlans.Where(s => s.Id == change.Id), change.UpdatedAtUtc, cancellationToken);
                }
            }
            foreach (Chord chord in request.CustomChords)
            {
                await AcknowledgeAsync(_dbContext.Chords.Where(c => c.Id == chord.Id), chord.UpdatedAtUtc, cancellationToken);
            }
            await _dbContext.DeletedSongs.Where(d => d.UserId == localUserId && request.DeletedSongIds.Contains(d.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }
        while (request.Attempts.Count == SyncPushRequest.BATCH_SIZE || (request.Songs.Count > 0 && remainingSongs > 0) ||
            request.CustomChords.Count == SyncPushRequest.BATCH_SIZE || request.PracticeChanges.Count == SyncPushRequest.BATCH_SIZE ||
            request.DeletedSongIds.Count == SyncPushRequest.BATCH_SIZE);

        return (count, cursor);
    }

    private static Task<int> AcknowledgeAsync<T>(IQueryable<T> rows, DateTimeOffset version, CancellationToken cancellationToken)
        where T : class =>
        rows.Where(row => EF.Property<DateTimeOffset>(row, StorageShadowProperties.UpdatedAtUtc) == version)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => EF.Property<bool>(row, StorageShadowProperties.IsSynced), true)
                .SetProperty(row => EF.Property<SyncState>(row, StorageShadowProperties.SyncState), SyncState.Synced),
                cancellationToken);

    private async Task<SyncPushRequest> ReadBatchAsync(Guid localUserId, CancellationToken cancellationToken)
    {
        const int LIMIT = SyncPushRequest.BATCH_SIZE;
        SyncPushRequest request = new()
        {
            Attempts = (await _practiceRepository.GetUnsyncedAttemptsAsync(localUserId, LIMIT, cancellationToken)).ToList(),
            Songs = await _dbContext.Songs.AsNoTracking().Include(s => s.Files).Include(s => s.Sections)
                .Where(s => s.UserId == localUserId && !EF.Property<bool>(s, StorageShadowProperties.IsSynced))
                .OrderBy(s => s.Id).Take(1).ToListAsync(cancellationToken),
            DeletedSongIds = await _dbContext.DeletedSongs.Where(d => d.UserId == localUserId)
                .Select(d => d.Id).Take(LIMIT).ToListAsync(cancellationToken),
            UserSettings = await _dbContext.UserSettings.AsNoTracking()
                .FirstOrDefaultAsync(s => s.UserId == localUserId && !EF.Property<bool>(s, StorageShadowProperties.IsSynced), cancellationToken),
            CustomChords = await _dbContext.Chords.AsNoTracking().Include(c => c.Shapes)
                .Where(c => c.IsCustom && c.UserId == localUserId && !EF.Property<bool>(c, StorageShadowProperties.IsSynced))
                .OrderBy(c => c.Id).Take(LIMIT).ToListAsync(cancellationToken),
            PracticeChanges = await _dbContext.PracticeSessions.AsNoTracking()
                .Where(s => s.UserId == localUserId && !EF.Property<bool>(s, StorageShadowProperties.IsSynced))
                .OrderBy(s => s.Id).Take(LIMIT)
                .Select(s => new PracticeChange(EF.Property<DateTimeOffset>(s, StorageShadowProperties.UpdatedAtUtc), s, null))
                .ToListAsync(cancellationToken)
        };

        request.PracticeChanges.AddRange(await _dbContext.PracticePlans.AsNoTracking()
            .Where(s => s.UserId == localUserId && !EF.Property<bool>(s, StorageShadowProperties.IsSynced))
            .OrderBy(s => s.Id).Take(LIMIT - request.PracticeChanges.Count)
            .Select(s => new PracticeChange(EF.Property<DateTimeOffset>(s, StorageShadowProperties.UpdatedAtUtc), null, s))
            .ToListAsync(cancellationToken));
        if (request.UserSettings is not null)
        {
            request.CustomTunings = (await _settingsRepository.GetCustomTuningsAsync(localUserId, cancellationToken)).ToList();
        }
        foreach (Song song in request.Songs)
        {
            await TablatureFiles.PackAsync(song, cancellationToken);
        }

        return request;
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
                UserId = localUserId,
                UpdatedAtUtc = chord.UpdatedAtUtc,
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
            if (await _dbContext.Songs.AsNoTracking().AnyAsync(s => s.Id == song.Id &&
                    (s.UserId != localUserId || s.UpdatedAtUtc > song.UpdatedAtUtc), cancellationToken) ||
                await _dbContext.DeletedSongs.AnyAsync(d => d.Id == song.Id, cancellationToken))
            {
                continue;
            }

            song.UserId = localUserId;
            await TablatureFiles.RestoreAsync(song, cancellationToken);
            Song merged = await _songRepository.MergeSongAsync(song, cancellationToken);
            if (merged.UpdatedAtUtc == song.UpdatedAtUtc)
            {
                MarkEntitySynced(merged);
            }
            pulledSongsCount++;
        }

        foreach (var deletedSongId in pull.DeletedSongIds)
        {
            await _songRepository.ApplyRemoteDeletionAsync(localUserId, deletedSongId, cancellationToken);
        }

        foreach (PracticeChange change in pull.PracticeChanges)
        {
            if (change.Session is PracticeSession session)
            {
                session.UserId = localUserId;
                await MergePracticeAsync(_dbContext.PracticeSessions, session, change, cancellationToken);
            }
            else if (change.Plan is PracticePlan plan)
            {
                plan.UserId = localUserId;
                await MergePracticeAsync(_dbContext.PracticePlans, plan, change, cancellationToken);
            }
        }

        if (pull.UserSettings is not null)
        {
            UserSettings? localSettings = await _dbContext.UserSettings
                .FirstOrDefaultAsync(s => s.UserId == localUserId, cancellationToken);

            if (localSettings is not null)
            {
                await _dbContext.Entry(localSettings).ReloadAsync(cancellationToken);
            }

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

                _dbContext.Entry(localSettings)
                    .Property<string?>(StorageShadowProperties.CustomTuningsJson)
                    .CurrentValue = TuningJsonSerializer.SerializeTuningList(pull.CustomTunings);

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

        foreach (TheorySkill completed in pull.Aggregates.TheorySkills.Where(skill => skill.Status == Core.Enums.TheoryTopicStatus.Completed))
        {
            TheorySkill? local = await _dbContext.TheorySkills.SingleOrDefaultAsync(
                skill => skill.UserId == localUserId && skill.TheoryTopicId == completed.TheoryTopicId, cancellationToken);
            if (local is not null)
            {
                local.Status = Core.Enums.TheoryTopicStatus.Completed;
            }
        }

        User user = await _dbContext.Users.SingleAsync(u => u.Id == localUserId, cancellationToken);
        user.LastSyncedAtUtc = DateTimeOffset.UtcNow;

        var newCursor = Math.Max(currentCursor, pull.CursorTicks);
        await SetLastPullCursorAsync(localUserId, deviceId, newCursor, cancellationToken);

        if (_dbContext.ChangeTracker.HasChanges())
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return (pulledAttemptsCount, pulledSongsCount, newCursor);
    }

    private async Task MergePracticeAsync<T>(
        DbSet<T> rows, T incoming, PracticeChange change, CancellationToken cancellationToken) where T : class
    {
        T? current = await rows.FindAsync([change.Id], cancellationToken);
        if (current is null)
        {
            current = incoming;
            rows.Add(current);
        }
        else
        {
            if (_dbContext.Entry(current).Property<Guid>("UserId").CurrentValue != _dbContext.Entry(incoming).Property<Guid>("UserId").CurrentValue ||
                _dbContext.Entry(current).Property<DateTimeOffset>(StorageShadowProperties.UpdatedAtUtc).CurrentValue >= change.UpdatedAtUtc)
            {
                return;
            }
            _dbContext.Entry(current).CurrentValues.SetValues(incoming);
        }

        _dbContext.Entry(current).Property<DateTimeOffset>(StorageShadowProperties.UpdatedAtUtc).CurrentValue = change.UpdatedAtUtc;
        MarkEntitySynced(current);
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
