using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Server.Data;
using VoidGuitar.Storage;
using VoidGuitar.Storage.Repositories;
using VoidGuitar.Storage.Serialization;
using VoidGuitar.Storage.Sync;

namespace VoidGuitar.Server.Services;

public sealed class SyncServerService
{
    private readonly VoidGuitarServerDbContext _dbContext;

    public SyncServerService(VoidGuitarServerDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    private async Task LockAccountAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (_dbContext.Database.IsNpgsql())
        {
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({userId.ToString()}, 0))", cancellationToken);
        }

        if (!await _dbContext.Accounts.AnyAsync(account => account.Id == userId, cancellationToken))
        {
            throw new InvalidDataException("Account does not exist.");
        }
    }

    public async Task DeleteAccountAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        await LockAccountAsync(userId, cancellationToken);
        await _dbContext.Songs.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.DeletedSongs.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.CustomChords.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.PracticeAttempts.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.PracticeRecords.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.ChordSkills.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.ChordTransitionSkills.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.TheorySkills.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.ExerciseProgresses.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.SongProgresses.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.UserSettings.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _dbContext.Accounts.Where(account => account.Id == userId).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<SyncPushResponse> PushAsync(
        Guid userId,
        SyncPushRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        IDbContextTransaction? ownedTransaction = null;
        if (_dbContext.Database.CurrentTransaction is null)
        {
            ownedTransaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        }

        try
        {
            await LockAccountAsync(userId, cancellationToken);
            long previousCursor = await GetMaxTickAsync(userId, cancellationToken);
            long nextTick = previousCursor + 1;
            foreach (PracticeChange change in request.PracticeChanges.DistinctBy(c => (c.Id, c.Kind)))
            {
                PracticeRecord? record = await _dbContext.PracticeRecords.FindAsync([userId, change.Id, change.Kind], cancellationToken);
                if (record is null)
                {
                    record = new PracticeRecord { UserId = userId, Id = change.Id, Kind = change.Kind };
                    _dbContext.PracticeRecords.Add(record);
                }
                if (record.UpdatedAtUtc <= change.UpdatedAtUtc)
                {
                    record.UpdatedAtUtc = change.UpdatedAtUtc;
                    record.Payload = StorageJsonOptions.Serialize(change);
                    record.ServerSyncTicks = nextTick++;
                }
            }
            var maxAssignedTick = nextTick - 1;
            var now = DateTimeOffset.UtcNow;

            var (acceptedAttempts, duplicateAttempts, tickAfterAttempts) =
                await UpsertAttemptsAsync(userId, request.Attempts, now, nextTick, cancellationToken);
            nextTick = tickAfterAttempts;
            maxAssignedTick = Math.Max(maxAssignedTick, nextTick - 1);

            var (upsertedSongs, tickAfterSongs) =
                await UpsertSongsAsync(userId, request.Songs, request.DeletedSongIds, nextTick, cancellationToken);
            nextTick = tickAfterSongs;
            maxAssignedTick = Math.Max(maxAssignedTick, nextTick - 1);

            var tickAfterChords = await UpsertCustomChordsAsync(userId, request.CustomChords, nextTick, cancellationToken);
            nextTick = tickAfterChords;
            maxAssignedTick = Math.Max(maxAssignedTick, nextTick - 1);

            var (settingsUpdated, tickAfterSettings) =
                await UpsertUserSettingsAsync(userId, request.UserSettings, request.CustomTunings, nextTick, cancellationToken);
            maxAssignedTick = Math.Max(maxAssignedTick, tickAfterSettings - 1);

            await _dbContext.SaveChangesAsync(cancellationToken);

            if (acceptedAttempts > 0 || upsertedSongs > 0)
            {
                await RecalculateAggregatesAsync(userId, request, cancellationToken);
            }
            SyncAggregatesSnapshot aggregates = await LoadAggregatesSnapshotAsync(userId, cancellationToken);

            if (ownedTransaction is not null)
            {
                await ownedTransaction.CommitAsync(cancellationToken);
            }

            return new SyncPushResponse
            {
                AcceptedAttemptsCount = acceptedAttempts,
                DuplicateAttemptsIgnoredCount = duplicateAttempts,
                UpsertedSongsCount = upsertedSongs,
                UserSettingsUpdated = settingsUpdated,
                PreviousCursorTicks = previousCursor,
                ServerCursorTicks = maxAssignedTick,
                Aggregates = aggregates
            };
        }
        catch
        {
            if (ownedTransaction is not null)
            {
                await ownedTransaction.RollbackAsync(cancellationToken);
            }
            throw;
        }
        finally
        {
            if (ownedTransaction is not null)
            {
                await ownedTransaction.DisposeAsync();
            }
        }
    }

    public async Task<SyncPullResponse> PullAsync(
        Guid userId,
        long sinceCursorTicks,
        CancellationToken cancellationToken = default)
    {
        // Keep all delta queries on the same snapshot so another push cannot advance a partial pull.
        await using IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(
            _dbContext.Database.IsNpgsql() ? System.Data.IsolationLevel.RepeatableRead : System.Data.IsolationLevel.Serializable,
            cancellationToken);
        List<PracticeRecord> records = await _dbContext.PracticeRecords.AsNoTracking()
            .Where(record => record.UserId == userId && record.ServerSyncTicks > sinceCursorTicks)
            .ToListAsync(cancellationToken);

        var attemptsWithTicks = await _dbContext.PracticeAttempts
            .AsNoTracking()
            .Where(a => a.UserId == userId &&
                        EF.Property<long>(a, VoidGuitarServerDbContext.ServerSyncTicksShadow) > sinceCursorTicks)
            .Select(a => new
            {
                Attempt = a,
                Tick = EF.Property<long>(a, VoidGuitarServerDbContext.ServerSyncTicksShadow)
            })
            .ToListAsync(cancellationToken);

        var attempts = attemptsWithTicks
            .Select(x => x.Attempt)
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .ToList();

        var songsWithTicks = await _dbContext.Songs
            .AsNoTracking()
            .Include(s => s.Files)
            .Include(s => s.Sections)
            .Where(s => s.UserId == userId &&
                        EF.Property<long>(s, VoidGuitarServerDbContext.ServerSyncTicksShadow) > sinceCursorTicks)
            .Select(s => new
            {
                Song = s,
                Tick = EF.Property<long>(s, VoidGuitarServerDbContext.ServerSyncTicksShadow)
            })
            .ToListAsync(cancellationToken);

        var songs = songsWithTicks.Select(x => x.Song).ToList();
        foreach (var song in songs)
        {
            song.Sections = song.Sections.OrderBy(sec => sec.StartBar).ToList();
        }

        var deletedSongs = await _dbContext.DeletedSongs
            .AsNoTracking()
            .Where(d => d.UserId == userId && d.ServerSyncTicks > sinceCursorTicks)
            .ToListAsync(cancellationToken);

        var customChordRecords = await _dbContext.CustomChords
            .AsNoTracking()
            .Where(c => c.UserId == userId && c.ServerSyncTicks > sinceCursorTicks)
            .ToListAsync(cancellationToken);

        var customChords = customChordRecords
            .Select(r => StorageJsonOptions.DeserializeOrDefault<Chord?>(r.ChordJson, () => null))
            .Where(c => c is not null)
            .Select(c => c!)
            .ToList();

        var settingsWithTick = await _dbContext.UserSettings
            .AsNoTracking()
            .Where(s => s.UserId == userId &&
                        EF.Property<long>(s, VoidGuitarServerDbContext.ServerSyncTicksShadow) > sinceCursorTicks)
            .Select(s => new
            {
                Settings = s,
                CustomTuningsJson = EF.Property<string?>(s, StorageShadowProperties.CustomTuningsJson),
                Tick = EF.Property<long>(s, VoidGuitarServerDbContext.ServerSyncTicksShadow)
            })
            .FirstOrDefaultAsync(cancellationToken);

        var aggregates = await LoadAggregatesSnapshotAsync(userId, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        long newCursor = records.Count == 0 ? sinceCursorTicks : records.Max(row => row.ServerSyncTicks);
        if (attemptsWithTicks.Count > 0)
        {
            newCursor = Math.Max(newCursor, attemptsWithTicks.Max(x => x.Tick));
        }
        if (songsWithTicks.Count > 0)
        {
            newCursor = Math.Max(newCursor, songsWithTicks.Max(x => x.Tick));
        }
        if (deletedSongs.Count > 0)
        {
            newCursor = Math.Max(newCursor, deletedSongs.Max(x => x.ServerSyncTicks));
        }
        if (customChordRecords.Count > 0)
        {
            newCursor = Math.Max(newCursor, customChordRecords.Max(x => x.ServerSyncTicks));
        }
        if (settingsWithTick is not null)
        {
            newCursor = Math.Max(newCursor, settingsWithTick.Tick);
        }

        return new SyncPullResponse
        {
            CursorTicks = newCursor,
            PracticeChanges = records.Select(row => System.Text.Json.JsonSerializer.Deserialize<PracticeChange>(
                row.Payload, StorageJsonOptions.Default)!).ToList(),
            Attempts = attempts,
            Songs = songs,
            DeletedSongIds = deletedSongs.Select(d => d.SongId).Distinct().ToList(),
            UserSettings = settingsWithTick?.Settings,
            CustomTunings = TuningJsonSerializer.DeserializeTuningList(settingsWithTick?.CustomTuningsJson),
            CustomChords = customChords,
            Aggregates = aggregates
        };
    }

    private async Task<long> GetMaxTickAsync(Guid userId, CancellationToken cancellationToken)
    {
        var maxAttemptsTick = await _dbContext.PracticeAttempts
            .Where(a => a.UserId == userId)
            .Select(a => (long?)EF.Property<long>(a, VoidGuitarServerDbContext.ServerSyncTicksShadow))
            .MaxAsync(cancellationToken) ?? 0L;

        var maxSongsTick = await _dbContext.Songs
            .Where(s => s.UserId == userId)
            .Select(s => (long?)EF.Property<long>(s, VoidGuitarServerDbContext.ServerSyncTicksShadow))
            .MaxAsync(cancellationToken) ?? 0L;

        var maxDeletedTick = await _dbContext.DeletedSongs
            .Where(d => d.UserId == userId)
            .Select(d => (long?)d.ServerSyncTicks)
            .MaxAsync(cancellationToken) ?? 0L;

        var maxSettingsTick = await _dbContext.UserSettings
            .Where(s => s.UserId == userId)
            .Select(s => (long?)EF.Property<long>(s, VoidGuitarServerDbContext.ServerSyncTicksShadow))
            .MaxAsync(cancellationToken) ?? 0L;

        var maxChordsTick = await _dbContext.CustomChords
            .Where(c => c.UserId == userId)
            .Select(c => (long?)c.ServerSyncTicks)
            .MaxAsync(cancellationToken) ?? 0L;

        var maxExisting = Math.Max(
            Math.Max(maxAttemptsTick, maxSongsTick),
            Math.Max(maxDeletedTick, Math.Max(maxSettingsTick, maxChordsTick)));

        long maxPractice = await _dbContext.PracticeRecords.Where(record => record.UserId == userId)
            .MaxAsync(record => (long?)record.ServerSyncTicks, cancellationToken) ?? 0L;
        return Math.Max(maxPractice, maxExisting);
    }

    private async Task<(int Accepted, int Duplicates, long NextTick)> UpsertAttemptsAsync(
        Guid userId,
        List<PracticeAttempt> incoming,
        DateTimeOffset now,
        long nextTick,
        CancellationToken cancellationToken)
    {
        if (incoming.Count == 0)
        {
            return (0, 0, nextTick);
        }

        var deduplicated = incoming
            .Where(a => a is not null)
            .GroupBy(a => a.Id == Guid.Empty ? Guid.NewGuid() : a.Id)
            .Select(g =>
            {
                var first = g.First();
                if (first.Id == Guid.Empty)
                {
                    first.Id = g.Key;
                }
                return first;
            })
            .ToList();

        var ids = deduplicated.Select(a => a.Id).ToList();
        if (await _dbContext.PracticeAttempts.AnyAsync(a => a.UserId != userId && ids.Contains(a.Id), cancellationToken))
        {
            throw new InvalidDataException("Attempt identifier belongs to another account.");
        }

        var existingIds = (await _dbContext.PracticeAttempts
                .AsNoTracking()
                .Where(a => ids.Contains(a.Id))
                .Select(a => a.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var accepted = 0;
        var duplicates = incoming.Count - deduplicated.Count;

        foreach (var attempt in deduplicated.OrderBy(a => a.CreatedAtUtc).ThenBy(a => a.Id))
        {
            if (existingIds.Contains(attempt.Id))
            {
                duplicates++;
                continue;
            }

            var entity = new PracticeAttempt
            {
                Id = attempt.Id,
                UserId = userId,
                PracticeSessionId = attempt.PracticeSessionId,
                ModuleType = attempt.ModuleType,
                SubMode = attempt.SubMode,
                TargetChordId = attempt.TargetChordId,
                FromChordId = attempt.FromChordId,
                ToChordId = attempt.ToChordId,
                TheoryTopicId = attempt.TheoryTopicId,
                ExerciseId = attempt.ExerciseId,
                SongId = attempt.SongId,
                SongSectionId = attempt.SongSectionId,
                Outcome = attempt.Outcome,
                VerificationMethod = attempt.VerificationMethod,
                HintsUsed = attempt.HintsUsed,
                ResponseTimeMs = attempt.ResponseTimeMs,
                TransitionTimeMs = attempt.TransitionTimeMs,
                Bpm = attempt.Bpm,
                RhythmOffsetMs = attempt.RhythmOffsetMs,
                AudioConfidence = attempt.AudioConfidence,
                DetailsJson = attempt.DetailsJson,
                CreatedAtUtc = attempt.CreatedAtUtc == default ? now : attempt.CreatedAtUtc,
                IsSynced = true,
                SyncedAtUtc = now
            };

            var entry = _dbContext.PracticeAttempts.Add(entity);
            entry.Property(VoidGuitarServerDbContext.ServerSyncTicksShadow).CurrentValue = nextTick++;
            accepted++;
        }

        return (accepted, duplicates, nextTick);
    }

    private async Task<(int UpsertedCount, long NextTick)> UpsertSongsAsync(
        Guid userId,
        List<Song> songs,
        List<Guid> deletedSongIds,
        long nextTick,
        CancellationToken cancellationToken)
    {
        var upserted = 0;

        foreach (var song in songs)
        {
            var songId = song.Id == Guid.Empty ? Guid.NewGuid() : song.Id;
            var existing = await _dbContext.Songs
                .Include(s => s.Files)
                .Include(s => s.Sections)
                .FirstOrDefaultAsync(s => s.Id == songId, cancellationToken);

            List<Guid> fileIds = song.Files.Select(file => file.Id).ToList();
            List<Guid> sectionIds = song.Sections.Select(section => section.Id).ToList();
            if ((existing is not null && existing.UserId != userId) ||
                await _dbContext.SongFiles.AnyAsync(f => f.SongId != songId && fileIds.Contains(f.Id), cancellationToken) ||
                await _dbContext.SongSections.AnyAsync(s => s.SongId != songId && sectionIds.Contains(s.Id), cancellationToken))
            {
                throw new InvalidDataException("Conflicting song or child identifier.");
            }

            if (await _dbContext.DeletedSongs.AnyAsync(d => d.UserId == userId && d.SongId == songId, cancellationToken))
            {
                continue;
            }

            if (existing is null)
            {
                var created = new Song
                {
                    Id = songId,
                    UserId = userId,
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
                    Repertoire = song.Repertoire,
                    ExternalUrl = song.ExternalUrl,
                    IsBuiltInDemo = song.IsBuiltInDemo,
                    CreatedAtUtc = song.CreatedAtUtc == default ? DateTimeOffset.UtcNow : song.CreatedAtUtc,
                    UpdatedAtUtc = song.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : song.UpdatedAtUtc,
                    Files = song.Files.Select(f => new SongFile
                    {
                        Id = f.Id == Guid.Empty ? Guid.NewGuid() : f.Id,
                        SongId = songId,
                        FileName = f.FileName,
                        FileExtension = f.FileExtension,
                        StoragePath = f.StoragePath,
                        Content = f.Content,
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
                        Id = sec.Id == Guid.Empty ? Guid.NewGuid() : sec.Id,
                        SongId = songId,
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
                };

                var entry = _dbContext.Songs.Add(created);
                entry.Property(VoidGuitarServerDbContext.ServerSyncTicksShadow).CurrentValue = nextTick++;
                upserted++;
            }
            else if (song.UpdatedAtUtc >= existing.UpdatedAtUtc)
            {
                existing.Title = song.Title;
                existing.Artist = song.Artist;
                existing.Genre = song.Genre;
                existing.CoverImagePath = song.CoverImagePath;
                existing.OriginalBpm = song.OriginalBpm;
                existing.CurrentPracticeBpm = song.CurrentPracticeBpm;
                existing.TuningId = song.TuningId;
                existing.CapoFret = song.CapoFret;
                existing.Difficulty = song.Difficulty;
                existing.Status = song.Status;
                existing.ChordSymbols = [.. song.ChordSymbols];
                existing.Notes = song.Notes;
                existing.Repertoire = song.Repertoire;
                existing.ExternalUrl = song.ExternalUrl;
                existing.IsBuiltInDemo = song.IsBuiltInDemo;
                existing.UpdatedAtUtc = song.UpdatedAtUtc;

                SyncFiles(existing, song.Files);
                SyncSections(existing, song.Sections);

                _dbContext.Entry(existing).Property(VoidGuitarServerDbContext.ServerSyncTicksShadow).CurrentValue = nextTick++;
                upserted++;
            }
        }

        foreach (var deletedId in deletedSongIds.Distinct())
        {
            var existing = await _dbContext.Songs
                .FirstOrDefaultAsync(s => s.Id == deletedId && s.UserId == userId, cancellationToken);
            if (existing is not null)
            {
                _dbContext.Songs.Remove(existing);
            }

            if (await _dbContext.DeletedSongs.AnyAsync(row => row.UserId == userId && row.SongId == deletedId, cancellationToken))
            {
                continue;
            }

            _dbContext.DeletedSongs.Add(new ServerDeletedSong
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = deletedId,
                ServerSyncTicks = nextTick++
            });
        }

        return (upserted, nextTick);
    }

    private async Task<long> UpsertCustomChordsAsync(
        Guid userId,
        List<Chord> customChords,
        long nextTick,
        CancellationToken cancellationToken)
    {
        foreach (var chord in customChords)
        {
            if (string.IsNullOrWhiteSpace(chord.Id))
            {
                continue;
            }

            var json = StorageJsonOptions.Serialize(chord);
            var existing = await _dbContext.CustomChords
                .FirstOrDefaultAsync(c => c.UserId == userId && c.ChordId == chord.Id, cancellationToken);

            if (existing is null)
            {
                _dbContext.CustomChords.Add(new ServerCustomChord
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    ChordId = chord.Id,
                    ChordJson = json,
                    ServerSyncTicks = nextTick++
                });
            }
            else if (!string.Equals(existing.ChordJson, json, StringComparison.Ordinal))
            {
                existing.ChordJson = json;
                existing.ServerSyncTicks = nextTick++;
            }
        }

        return nextTick;
    }

    private async Task<(bool Updated, long NextTick)> UpsertUserSettingsAsync(
        Guid userId,
        UserSettings? incoming,
        List<Core.Music.Tuning>? customTunings,
        long nextTick,
        CancellationToken cancellationToken)
    {
        if (incoming is null)
        {
            return (false, nextTick);
        }

        var existing = await _dbContext.UserSettings
            .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);

        if (existing is null)
        {
            var created = new UserSettings
            {
                Id = incoming.Id == Guid.Empty ? Guid.NewGuid() : incoming.Id,
                UserId = userId,
                Theme = incoming.Theme,
                GuitarType = incoming.GuitarType,
                ActiveTuningId = incoming.ActiveTuningId,
                CapoFret = incoming.CapoFret,
                DiagramOrientation = incoming.DiagramOrientation,
                ShowNoteNamesInDiagrams = incoming.ShowNoteNamesInDiagrams,
                DailyGoalMinutes = incoming.DailyGoalMinutes,
                AdaptiveModeEnabled = incoming.AdaptiveModeEnabled,
                AutoAdjustBpmInTransitions = incoming.AutoAdjustBpmInTransitions,
                DefaultVerificationMode = incoming.DefaultVerificationMode,
                DefaultTargetBpm = incoming.DefaultTargetBpm,
                ExcludedChordIds = [.. incoming.ExcludedChordIds],
                PrioritizedChordIds = [.. incoming.PrioritizedChordIds],
                UpdatedAtUtc = incoming.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : incoming.UpdatedAtUtc
            };

            var entry = _dbContext.UserSettings.Add(created);
            entry.Property(VoidGuitarServerDbContext.ServerSyncTicksShadow).CurrentValue = nextTick++;
            if (customTunings is not null)
            {
                entry.Property<string?>(StorageShadowProperties.CustomTuningsJson).CurrentValue =
                    TuningJsonSerializer.SerializeTuningList(customTunings);
            }

            return (true, nextTick);
        }

        if (incoming.UpdatedAtUtc < existing.UpdatedAtUtc)
        {
            return (false, nextTick);
        }

        existing.Theme = incoming.Theme;
        existing.GuitarType = incoming.GuitarType;
        existing.ActiveTuningId = incoming.ActiveTuningId;
        existing.CapoFret = incoming.CapoFret;
        existing.DiagramOrientation = incoming.DiagramOrientation;
        existing.ShowNoteNamesInDiagrams = incoming.ShowNoteNamesInDiagrams;
        existing.DailyGoalMinutes = incoming.DailyGoalMinutes;
        existing.AdaptiveModeEnabled = incoming.AdaptiveModeEnabled;
        existing.AutoAdjustBpmInTransitions = incoming.AutoAdjustBpmInTransitions;
        existing.DefaultVerificationMode = incoming.DefaultVerificationMode;
        existing.DefaultTargetBpm = incoming.DefaultTargetBpm;
        existing.ExcludedChordIds = [.. incoming.ExcludedChordIds];
        existing.PrioritizedChordIds = [.. incoming.PrioritizedChordIds];
        existing.UpdatedAtUtc = incoming.UpdatedAtUtc;

        var existingEntry = _dbContext.Entry(existing);
        existingEntry.Property(VoidGuitarServerDbContext.ServerSyncTicksShadow).CurrentValue = nextTick++;
        if (customTunings is not null)
        {
            existingEntry.Property<string?>(StorageShadowProperties.CustomTuningsJson).CurrentValue =
                TuningJsonSerializer.SerializeTuningList(customTunings);
        }

        return (true, nextTick);
    }

    private async Task RecalculateAggregatesAsync(
        Guid userId,
        SyncPushRequest request,
        CancellationToken cancellationToken)
    {
        string?[] chords = request.Attempts.Select(a => a.TargetChordId).OfType<string>().Distinct().ToArray();
        string?[] fromChords = request.Attempts.Select(a => a.FromChordId).OfType<string>().Distinct().ToArray();
        string?[] topics = request.Attempts.Select(a => a.TheoryTopicId).OfType<string>().Distinct().ToArray();
        string?[] exercises = request.Attempts.Select(a => a.ExerciseId).OfType<string>().Distinct().ToArray();
        Guid[] songs = request.Attempts.Select(a => a.SongId).OfType<Guid>().Concat(request.Songs.Select(s => s.Id)).Distinct().ToArray();

        List<PracticeAttempt> attempts = (await _dbContext.PracticeAttempts
                .AsNoTracking()
                .Where(a => a.UserId == userId && (chords.Contains(a.TargetChordId) ||
                    fromChords.Contains(a.FromChordId) || topics.Contains(a.TheoryTopicId) ||
                    exercises.Contains(a.ExerciseId) || (a.SongId.HasValue && songs.Contains(a.SongId.Value))))
                .ToListAsync(cancellationToken))
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .ToList();

        var exerciseStartBpms = DefaultExerciseCatalog.All
            .ToDictionary(e => e.Id, e => e.RecommendedStartBpm, StringComparer.Ordinal);

        var songOriginalBpms = await _dbContext.Songs
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .ToDictionaryAsync(s => s.Id, s => s.OriginalBpm, cancellationToken);

        await RebuildChordSkillsAsync(userId, attempts.Where(a => chords.Contains(a.TargetChordId)).ToList(), cancellationToken);
        await RebuildTransitionSkillsAsync(userId, attempts.Where(a => fromChords.Contains(a.FromChordId)).ToList(), cancellationToken);
        await RebuildTheorySkillsAsync(userId, attempts.Where(a => topics.Contains(a.TheoryTopicId)).ToList(), cancellationToken);
        await RebuildExerciseProgressAsync(userId, attempts.Where(a => exercises.Contains(a.ExerciseId)).ToList(), exerciseStartBpms, cancellationToken);
        await RebuildSongProgressAsync(userId, attempts.Where(a => a.SongId.HasValue && songs.Contains(a.SongId.Value)).ToList(), songOriginalBpms, cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<SyncAggregatesSnapshot> LoadAggregatesSnapshotAsync(
        Guid userId,
        CancellationToken cancellationToken) =>
        new()
        {
            ChordSkills = await _dbContext.ChordSkills.AsNoTracking().Where(s => s.UserId == userId).ToListAsync(cancellationToken),
            ChordTransitionSkills = await _dbContext.ChordTransitionSkills.AsNoTracking().Where(t => t.UserId == userId).ToListAsync(cancellationToken),
            TheorySkills = await _dbContext.TheorySkills.AsNoTracking().Where(s => s.UserId == userId).ToListAsync(cancellationToken),
            ExerciseProgresses = await _dbContext.ExerciseProgresses.AsNoTracking().Where(p => p.UserId == userId).ToListAsync(cancellationToken),
            SongProgresses = await _dbContext.SongProgresses.AsNoTracking().Where(p => p.UserId == userId).ToListAsync(cancellationToken)
        };

    private async Task RebuildChordSkillsAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        CancellationToken cancellationToken)
    {
        string?[] ids = attempts.Select(a => a.TargetChordId).Distinct().ToArray();
        List<ChordSkill> existing = await _dbContext.ChordSkills.Where(row => row.UserId == userId && ids.Contains(row.ChordId)).ToListAsync(cancellationToken);
        var map = existing.ToDictionary(s => s.ChordId, StringComparer.Ordinal);
        foreach (var row in map.Values)
        {
            SkillAggregateCalculator.ResetChordSkillAggregates(row);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsChordAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var chordId = attempt.TargetChordId!;
            if (!map.TryGetValue(chordId, out var skill))
            {
                skill = new ChordSkill { Id = Guid.NewGuid(), UserId = userId, ChordId = chordId };
                map[chordId] = skill;
                _dbContext.ChordSkills.Add(skill);
            }

            SkillAggregateCalculator.ApplyChordAttempt(skill, attempt);
        }

        foreach (var row in existing)
        {
            if (row.TotalAttempts == 0 && !row.IsExcluded && row.ManualPriority == 0)
            {
                _dbContext.ChordSkills.Remove(row);
                map.Remove(row.ChordId);
            }
        }

    }

    private async Task RebuildTransitionSkillsAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        CancellationToken cancellationToken)
    {
        string?[] ids = attempts.Select(a => a.FromChordId).Distinct().ToArray();
        List<ChordTransitionSkill> existing = await _dbContext.ChordTransitionSkills.Where(row => row.UserId == userId && ids.Contains(row.FromChordId)).ToListAsync(cancellationToken);
        var map = existing.ToDictionary(t => (t.FromChordId, t.ToChordId));
        var timesMap = new Dictionary<(string FromChordId, string ToChordId), List<int>>();

        foreach (var row in map.Values)
        {
            SkillAggregateCalculator.ResetTransitionSkillAggregates(row);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsTransitionAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var key = (attempt.FromChordId!, attempt.ToChordId!);
            if (!map.TryGetValue(key, out var skill))
            {
                skill = new ChordTransitionSkill
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    FromChordId = key.Item1,
                    ToChordId = key.Item2
                };
                map[key] = skill;
                _dbContext.ChordTransitionSkills.Add(skill);
            }

            if (!timesMap.TryGetValue(key, out var times))
            {
                times = [];
                timesMap[key] = times;
            }

            SkillAggregateCalculator.ApplyTransitionAttempt(skill, attempt, times);
        }

        foreach (var row in existing)
        {
            if (row.TotalAttempts == 0)
            {
                _dbContext.ChordTransitionSkills.Remove(row);
                map.Remove((row.FromChordId, row.ToChordId));
            }
        }

    }

    private async Task RebuildTheorySkillsAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        CancellationToken cancellationToken)
    {
        string?[] ids = attempts.Select(a => a.TheoryTopicId).Distinct().ToArray();
        List<TheorySkill> existing = await _dbContext.TheorySkills.Where(row => row.UserId == userId && ids.Contains(row.TheoryTopicId)).ToListAsync(cancellationToken);
        var map = existing.ToDictionary(s => s.TheoryTopicId, StringComparer.Ordinal);
        foreach (var row in map.Values)
        {
            SkillAggregateCalculator.ResetTheorySkillAggregates(row, preserveSkipped: true);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsTheoryAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var topicId = attempt.TheoryTopicId!;
            if (!map.TryGetValue(topicId, out var skill))
            {
                skill = new TheorySkill { Id = Guid.NewGuid(), UserId = userId, TheoryTopicId = topicId };
                map[topicId] = skill;
                _dbContext.TheorySkills.Add(skill);
            }

            SkillAggregateCalculator.ApplyTheoryAttempt(skill, attempt);
        }

        foreach (var row in existing)
        {
            if (row.TotalAttempts == 0 && row.Status is not (TheoryTopicStatus.Skipped or TheoryTopicStatus.Completed))
            {
                _dbContext.TheorySkills.Remove(row);
                map.Remove(row.TheoryTopicId);
            }
        }

    }

    private async Task RebuildExerciseProgressAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        IReadOnlyDictionary<string, int> exerciseStartBpms,
        CancellationToken cancellationToken)
    {
        string?[] ids = attempts.Select(a => a.ExerciseId).Distinct().ToArray();
        List<ExerciseProgress> existing = await _dbContext.ExerciseProgresses.Where(row => row.UserId == userId && ids.Contains(row.ExerciseId)).ToListAsync(cancellationToken);
        var map = existing.ToDictionary(p => p.ExerciseId, StringComparer.Ordinal);
        foreach (var row in map.Values)
        {
            var startBpm = exerciseStartBpms.GetValueOrDefault(row.ExerciseId, 60);
            SkillAggregateCalculator.ResetExerciseProgressAggregates(row, startBpm);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsExerciseAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var exerciseId = attempt.ExerciseId!;
            var startBpm = exerciseStartBpms.GetValueOrDefault(exerciseId, 60);
            if (!map.TryGetValue(exerciseId, out var progress))
            {
                progress = new ExerciseProgress
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    ExerciseId = exerciseId,
                    CurrentWorkingBpm = startBpm
                };
                map[exerciseId] = progress;
                _dbContext.ExerciseProgresses.Add(progress);
            }

            SkillAggregateCalculator.ApplyExerciseAttempt(progress, attempt, startBpm);
        }

        foreach (var row in existing)
        {
            if (row.TotalCompletions == 0)
            {
                _dbContext.ExerciseProgresses.Remove(row);
                map.Remove(row.ExerciseId);
            }
        }

    }

    private async Task RebuildSongProgressAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        IReadOnlyDictionary<Guid, int> songOriginalBpms,
        CancellationToken cancellationToken)
    {
        Guid?[] ids = attempts.Select(a => a.SongId).Distinct().ToArray();
        List<SongProgress> existing = await _dbContext.SongProgresses.Where(row => row.UserId == userId && ids.Contains(row.SongId)).ToListAsync(cancellationToken);
        var map = existing.ToDictionary(p => p.SongId);
        foreach (var row in map.Values)
        {
            SkillAggregateCalculator.ResetSongProgressAggregates(row);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsSongAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var songId = attempt.SongId!.Value;
            int? originalBpm = songOriginalBpms.TryGetValue(songId, out var bpm) ? bpm : null;
            if (!map.TryGetValue(songId, out var progress))
            {
                progress = new SongProgress { Id = Guid.NewGuid(), UserId = userId, SongId = songId };
                map[songId] = progress;
                _dbContext.SongProgresses.Add(progress);
            }

            SkillAggregateCalculator.ApplySongAttempt(progress, attempt, originalBpm);
        }

        foreach (var row in existing)
        {
            if (row.PlaythroughCount == 0)
            {
                _dbContext.SongProgresses.Remove(row);
                map.Remove(row.SongId);
            }
        }

    }

    private void SyncFiles(Song existing, List<SongFile> incoming)
    {
        var incomingIds = incoming.Select(f => f.Id).ToHashSet();
        var toRemove = existing.Files.Where(f => !incomingIds.Contains(f.Id)).ToList();
        _dbContext.SongFiles.RemoveRange(toRemove);

        foreach (var file in incoming)
        {
            var fileId = file.Id == Guid.Empty ? Guid.NewGuid() : file.Id;
            var current = existing.Files.FirstOrDefault(f => f.Id == fileId);
            if (current is null)
            {
                var added = new SongFile
                {
                    Id = fileId,
                    SongId = existing.Id,
                    FileName = file.FileName,
                    FileExtension = file.FileExtension,
                    StoragePath = file.StoragePath,
                    Content = file.Content,
                    FileSizeBytes = file.FileSizeBytes,
                    ContentHashSha256 = file.ContentHashSha256,
                    DetectedTempoBpm = file.DetectedTempoBpm,
                    DetectedTimeSignature = file.DetectedTimeSignature,
                    TotalBars = file.TotalBars,
                    TrackCount = file.TrackCount,
                    ImportedAtUtc = file.ImportedAtUtc
                };
                existing.Files.Add(added);
                _dbContext.Entry(added).State = EntityState.Added;
            }
            else
            {
                current.FileName = file.FileName;
                current.FileExtension = file.FileExtension;
                current.StoragePath = file.StoragePath;
                current.Content = file.Content ?? current.Content;
                current.FileSizeBytes = file.FileSizeBytes;
                current.ContentHashSha256 = file.ContentHashSha256;
                current.DetectedTempoBpm = file.DetectedTempoBpm;
                current.DetectedTimeSignature = file.DetectedTimeSignature;
                current.TotalBars = file.TotalBars;
                current.TrackCount = file.TrackCount;
                current.ImportedAtUtc = file.ImportedAtUtc;
            }
        }
    }

    private void SyncSections(Song existing, List<SongSection> incoming)
    {
        var incomingIds = incoming.Select(s => s.Id).ToHashSet();
        var toRemove = existing.Sections.Where(s => !incomingIds.Contains(s.Id)).ToList();
        _dbContext.SongSections.RemoveRange(toRemove);

        foreach (var sec in incoming)
        {
            var secId = sec.Id == Guid.Empty ? Guid.NewGuid() : sec.Id;
            var current = existing.Sections.FirstOrDefault(s => s.Id == secId);
            if (current is null)
            {
                var added = new SongSection
                {
                    Id = secId,
                    SongId = existing.Id,
                    Name = sec.Name,
                    Kind = sec.Kind,
                    StartBar = sec.StartBar,
                    EndBar = sec.EndBar,
                    CurrentBpm = sec.CurrentBpm,
                    TargetBpm = sec.TargetBpm,
                    MasteryScore = sec.MasteryScore,
                    ChordSymbols = [.. sec.ChordSymbols],
                    LastPracticedAtUtc = sec.LastPracticedAtUtc
                };
                existing.Sections.Add(added);
                _dbContext.Entry(added).State = EntityState.Added;
            }
            else
            {
                current.Name = sec.Name;
                current.Kind = sec.Kind;
                current.StartBar = sec.StartBar;
                current.EndBar = sec.EndBar;
                current.CurrentBpm = sec.CurrentBpm;
                current.TargetBpm = sec.TargetBpm;
                current.MasteryScore = sec.MasteryScore;
                current.ChordSymbols = [.. sec.ChordSymbols];
                current.LastPracticedAtUtc = sec.LastPracticedAtUtc;
            }
        }
    }
}
