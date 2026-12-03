using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Storage.Repositories;
using VoidGuitar.Storage.Serialization;

namespace VoidGuitar.Storage.Backup;

public sealed class DataExportImportService : IDataExportImportService
{
    private const string ZipBackupEntryName = "backup.json";
    private const string ZipManifestEntryName = "manifest.json";

    private readonly VoidGuitarDbContext _dbContext;
    private readonly IPracticeRepository _practiceRepository;
    private readonly ISongRepository _songRepository;
    private readonly IChordCatalogRepository _chordCatalogRepository;
    private readonly DatabaseInitializer _databaseInitializer;

    public DataExportImportService(
        VoidGuitarDbContext dbContext,
        IPracticeRepository practiceRepository,
        ISongRepository songRepository,
        IChordCatalogRepository chordCatalogRepository,
        DatabaseInitializer databaseInitializer)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _practiceRepository = practiceRepository ?? throw new ArgumentNullException(nameof(practiceRepository));
        _songRepository = songRepository ?? throw new ArgumentNullException(nameof(songRepository));
        _chordCatalogRepository = chordCatalogRepository ?? throw new ArgumentNullException(nameof(chordCatalogRepository));
        _databaseInitializer = databaseInitializer ?? throw new ArgumentNullException(nameof(databaseInitializer));
    }

    public async Task<VoidGuitarBackupPackage> ExportBackupPackageAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var user = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        var userSettings = await _dbContext.UserSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);

        var customTuningsJson = await _dbContext.UserSettings
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => EF.Property<string?>(s, StorageShadowProperties.CustomTuningsJson))
            .FirstOrDefaultAsync(cancellationToken);

        var customChords = await _dbContext.Chords
            .AsNoTracking()
            .Include(c => c.Shapes)
            .Where(c => c.IsCustom)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Symbol)
            .ToListAsync(cancellationToken);

        foreach (var chord in customChords)
        {
            chord.Shapes = chord.Shapes.OrderBy(s => s.VariantIndex).ToList();
        }

        var chordSkills = await _dbContext.ChordSkills
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.ChordId)
            .ToListAsync(cancellationToken);

        var transitionSkills = await _dbContext.ChordTransitionSkills
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderBy(t => t.FromChordId)
            .ThenBy(t => t.ToChordId)
            .ToListAsync(cancellationToken);

        var theorySkills = await _dbContext.TheorySkills
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.TheoryTopicId)
            .ToListAsync(cancellationToken);

        var exerciseProgresses = await _dbContext.ExerciseProgresses
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.ExerciseId)
            .ToListAsync(cancellationToken);

        var songs = await _dbContext.Songs
            .AsNoTracking()
            .Include(s => s.Files)
            .Include(s => s.Sections)
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.CreatedAtUtc)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        foreach (var song in songs)
        {
            song.Sections = song.Sections.OrderBy(sec => sec.StartBar).ToList();
        }

        var songProgresses = await _dbContext.SongProgresses
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.SongId)
            .ToListAsync(cancellationToken);

        var sessions = await _dbContext.PracticeSessions
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.StartedAtUtc)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        var attempts = (await _dbContext.PracticeAttempts
                .AsNoTracking()
                .Where(a => a.UserId == userId)
                .ToListAsync(cancellationToken))
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .ToList();

        var plans = await _dbContext.PracticePlans
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.PlanDate)
            .ThenBy(p => p.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return new VoidGuitarBackupPackage
        {
            SchemaVersion = VoidGuitarBackupPackage.CurrentSchemaVersion,
            ExportedAtUtc = DateTimeOffset.UtcNow,
            User = user,
            UserSettings = userSettings,
            CustomTunings = TuningJsonSerializer.DeserializeTuningList(customTuningsJson),
            CustomChords = customChords,
            ChordSkills = chordSkills,
            ChordTransitionSkills = transitionSkills,
            TheorySkills = theorySkills,
            ExerciseProgresses = exerciseProgresses,
            Songs = songs,
            SongProgresses = songProgresses,
            PracticeSessions = sessions,
            PracticeAttempts = attempts,
            PracticePlans = plans
        };
    }

    public async Task<string> ExportBackupJsonAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var package = await ExportBackupPackageAsync(userId, cancellationToken);
        return StorageJsonOptions.Serialize(package);
    }

    public async Task<byte[]> ExportBackupZipAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var package = await ExportBackupPackageAsync(userId, cancellationToken);
        var backupJson = StorageJsonOptions.Serialize(package);
        var manifestJson = StorageJsonOptions.Serialize(new
        {
            schemaVersion = package.SchemaVersion,
            exportedAtUtc = package.ExportedAtUtc,
            userId,
            songsCount = package.Songs.Count,
            attemptsCount = package.PracticeAttempts.Count,
            sessionsCount = package.PracticeSessions.Count
        });

        using var memoryStream = new MemoryStream();
        using (var archive = new ZipArchive(memoryStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            await WriteZipEntryAsync(archive, ZipBackupEntryName, backupJson, cancellationToken);
            await WriteZipEntryAsync(archive, ZipManifestEntryName, manifestJson, cancellationToken);
        }

        return memoryStream.ToArray();
    }

    public async Task<BackupImportResult> ImportBackupJsonAsync(
        string json,
        Guid? targetUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Backup JSON payload is empty.");
        }

        VoidGuitarBackupPackage? package;
        try
        {
            package = JsonSerializer.Deserialize<VoidGuitarBackupPackage>(json, StorageJsonOptions.Default);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Backup JSON payload is malformed.", ex);
        }

        ValidatePackage(package, targetUserId);
        var validPackage = package!;

        var effectiveUserId = targetUserId ?? validPackage.User!.Id;
        if (effectiveUserId == Guid.Empty)
        {
            effectiveUserId = StorageDefaults.DefaultLocalUserId;
        }

        IDbContextTransaction? ownedTransaction = null;
        if (_dbContext.Database.CurrentTransaction is null)
        {
            ownedTransaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        }

        try
        {
            await RestoreUserAndSettingsAsync(validPackage, effectiveUserId, cancellationToken);
            var importedChords = await RestoreCustomChordsAsync(validPackage.CustomChords, cancellationToken);
            var importedSongs = await RestoreSongsAsync(validPackage.Songs, effectiveUserId, cancellationToken);
            var importedSessions = await RestoreSessionsAsync(validPackage.PracticeSessions, effectiveUserId, cancellationToken);
            var importedPlans = await RestorePlansAsync(validPackage.PracticePlans, effectiveUserId, cancellationToken);

            var existingAttemptCountBefore = validPackage.PracticeAttempts.Count;
            var remappedAttempts = PrepareAttemptsForImport(validPackage.PracticeAttempts, effectiveUserId);
            var insertedAttempts = await _practiceRepository.RecordAttemptsBatchAsync(remappedAttempts, cancellationToken);
            var skippedAttempts = Math.Max(0, existingAttemptCountBefore - insertedAttempts);

            await PreserveUserOverridesAndRecalculateAsync(validPackage, effectiveUserId, cancellationToken);

            if (ownedTransaction is not null)
            {
                await ownedTransaction.CommitAsync(cancellationToken);
            }

            return new BackupImportResult(
                effectiveUserId,
                insertedAttempts,
                skippedAttempts,
                importedSongs,
                importedSessions,
                importedPlans,
                importedChords);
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

    public async Task<BackupImportResult> ImportBackupZipAsync(
        byte[] zipBytes,
        Guid? targetUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (zipBytes is null || zipBytes.Length == 0)
        {
            throw new InvalidDataException("Backup ZIP payload is empty.");
        }

        string json;
        try
        {
            using var stream = new MemoryStream(zipBytes, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            var entry = archive.GetEntry(ZipBackupEntryName)
                ?? throw new InvalidDataException($"Backup ZIP archive does not contain '{ZipBackupEntryName}'.");

            using var entryStream = entry.Open();
            using var reader = new StreamReader(entryStream, Encoding.UTF8);
            json = await reader.ReadToEndAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("Backup ZIP archive is invalid or corrupted.", ex);
        }

        return await ImportBackupJsonAsync(json, targetUserId, cancellationToken);
    }

    public async Task DeleteUserProfileDataAsync(
        Guid userId,
        bool reseedLocalDefaults = true,
        CancellationToken cancellationToken = default)
    {
        IDbContextTransaction? ownedTransaction = null;
        if (_dbContext.Database.CurrentTransaction is null)
        {
            ownedTransaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        }

        try
        {
            _dbContext.PracticeAttempts.RemoveRange(await _dbContext.PracticeAttempts.Where(a => a.UserId == userId).ToListAsync(cancellationToken));
            _dbContext.PracticeSessions.RemoveRange(await _dbContext.PracticeSessions.Where(s => s.UserId == userId).ToListAsync(cancellationToken));
            _dbContext.PracticePlans.RemoveRange(await _dbContext.PracticePlans.Where(p => p.UserId == userId).ToListAsync(cancellationToken));
            _dbContext.ChordSkills.RemoveRange(await _dbContext.ChordSkills.Where(s => s.UserId == userId).ToListAsync(cancellationToken));
            _dbContext.ChordTransitionSkills.RemoveRange(await _dbContext.ChordTransitionSkills.Where(t => t.UserId == userId).ToListAsync(cancellationToken));
            _dbContext.TheorySkills.RemoveRange(await _dbContext.TheorySkills.Where(s => s.UserId == userId).ToListAsync(cancellationToken));
            _dbContext.ExerciseProgresses.RemoveRange(await _dbContext.ExerciseProgresses.Where(p => p.UserId == userId).ToListAsync(cancellationToken));
            _dbContext.SongProgresses.RemoveRange(await _dbContext.SongProgresses.Where(p => p.UserId == userId).ToListAsync(cancellationToken));

            var songs = await _dbContext.Songs
                .Include(s => s.Files)
                .Include(s => s.Sections)
                .Where(s => s.UserId == userId)
                .ToListAsync(cancellationToken);
            _dbContext.Songs.RemoveRange(songs);

            var customChords = await _dbContext.Chords
                .Include(c => c.Shapes)
                .Where(c => c.IsCustom)
                .ToListAsync(cancellationToken);
            _dbContext.Chords.RemoveRange(customChords);

            _dbContext.UserSettings.RemoveRange(await _dbContext.UserSettings.Where(s => s.UserId == userId).ToListAsync(cancellationToken));
            _dbContext.DeviceSettings.RemoveRange(await _dbContext.DeviceSettings.Where(d => d.UserId == userId).ToListAsync(cancellationToken));
            _dbContext.Users.RemoveRange(await _dbContext.Users.Where(u => u.Id == userId).ToListAsync(cancellationToken));

            await _dbContext.SaveChangesAsync(cancellationToken);

            if (ownedTransaction is not null)
            {
                await ownedTransaction.CommitAsync(cancellationToken);
            }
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

        if (reseedLocalDefaults)
        {
            await _databaseInitializer.EnsureInitializedAsync(cancellationToken);
        }
    }

    private static void ValidatePackage(VoidGuitarBackupPackage? package, Guid? targetUserId)
    {
        if (package is null)
        {
            throw new InvalidDataException("Backup package could not be deserialized.");
        }

        if (package.SchemaVersion < 1 || package.SchemaVersion > VoidGuitarBackupPackage.CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Unsupported backup schema version: {package.SchemaVersion}.");
        }

        if (package.User is null && !targetUserId.HasValue)
        {
            throw new InvalidDataException("Backup package is missing user profile metadata.");
        }

        if (package.PracticeAttempts.Any(a => a is null) ||
            package.Songs.Any(s => s is null) ||
            package.CustomChords.Any(c => c is null))
        {
            throw new InvalidDataException("Backup package contains null entity entries.");
        }
    }

    private async Task RestoreUserAndSettingsAsync(
        VoidGuitarBackupPackage package,
        Guid effectiveUserId,
        CancellationToken cancellationToken)
    {
        var existingUser = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == effectiveUserId, cancellationToken);
        if (existingUser is null)
        {
            var sourceUser = package.User ?? new User { Id = effectiveUserId };
            _dbContext.Users.Add(new User
            {
                Id = effectiveUserId,
                DisplayName = string.IsNullOrWhiteSpace(sourceUser.DisplayName) ? "Гитарист" : sourceUser.DisplayName,
                Email = sourceUser.Email,
                ExternalAuthId = sourceUser.ExternalAuthId,
                CreatedAtUtc = sourceUser.CreatedAtUtc == default ? DateTimeOffset.UtcNow : sourceUser.CreatedAtUtc,
                UpdatedAtUtc = sourceUser.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : sourceUser.UpdatedAtUtc,
                LastSyncedAtUtc = sourceUser.LastSyncedAtUtc
            });
        }
        else if (package.User is not null)
        {
            existingUser.DisplayName = package.User.DisplayName;
            existingUser.Email = package.User.Email;
            existingUser.ExternalAuthId = package.User.ExternalAuthId;
            existingUser.LastSyncedAtUtc = package.User.LastSyncedAtUtc;
        }

        var existingSettings = await _dbContext.UserSettings.FirstOrDefaultAsync(s => s.UserId == effectiveUserId, cancellationToken);
        if (package.UserSettings is not null)
        {
            if (existingSettings is null)
            {
                existingSettings = new UserSettings
                {
                    Id = package.UserSettings.Id == Guid.Empty ? Guid.NewGuid() : package.UserSettings.Id,
                    UserId = effectiveUserId
                };
                _dbContext.UserSettings.Add(existingSettings);
            }

            existingSettings.Theme = package.UserSettings.Theme;
            existingSettings.GuitarType = package.UserSettings.GuitarType;
            existingSettings.ActiveTuningId = package.UserSettings.ActiveTuningId;
            existingSettings.CapoFret = package.UserSettings.CapoFret;
            existingSettings.DiagramOrientation = package.UserSettings.DiagramOrientation;
            existingSettings.ShowNoteNamesInDiagrams = package.UserSettings.ShowNoteNamesInDiagrams;
            existingSettings.DailyGoalMinutes = package.UserSettings.DailyGoalMinutes;
            existingSettings.AdaptiveModeEnabled = package.UserSettings.AdaptiveModeEnabled;
            existingSettings.AutoAdjustBpmInTransitions = package.UserSettings.AutoAdjustBpmInTransitions;
            existingSettings.DefaultVerificationMode = package.UserSettings.DefaultVerificationMode;
            existingSettings.DefaultTargetBpm = package.UserSettings.DefaultTargetBpm;
            existingSettings.ExcludedChordIds = [.. package.UserSettings.ExcludedChordIds];
            existingSettings.PrioritizedChordIds = [.. package.UserSettings.PrioritizedChordIds];
            existingSettings.UpdatedAtUtc = package.UserSettings.UpdatedAtUtc;
        }
        else if (existingSettings is null && package.CustomTunings.Count > 0)
        {
            existingSettings = new UserSettings
            {
                Id = Guid.NewGuid(),
                UserId = effectiveUserId,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _dbContext.UserSettings.Add(existingSettings);
        }

        if (existingSettings is not null && package.CustomTunings.Count > 0)
        {
            var currentJson = _dbContext.Entry(existingSettings)
                .Property<string?>(StorageShadowProperties.CustomTuningsJson)
                .CurrentValue;
            var mergedTunings = TuningJsonSerializer.DeserializeTuningList(currentJson);

            foreach (var tuning in package.CustomTunings)
            {
                if (string.IsNullOrWhiteSpace(tuning.Id))
                {
                    continue;
                }

                var idx = mergedTunings.FindIndex(t => string.Equals(t.Id, tuning.Id, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                {
                    mergedTunings[idx] = tuning;
                }
                else
                {
                    mergedTunings.Add(tuning);
                }
            }

            _dbContext.Entry(existingSettings)
                .Property<string?>(StorageShadowProperties.CustomTuningsJson)
                .CurrentValue = TuningJsonSerializer.SerializeTuningList(mergedTunings);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<int> RestoreCustomChordsAsync(
        List<Chord> customChords,
        CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var chord in customChords)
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
            count++;
        }

        return count;
    }

    private async Task<int> RestoreSongsAsync(
        List<Song> songs,
        Guid effectiveUserId,
        CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var song in songs)
        {
            var songId = song.Id == Guid.Empty ? Guid.NewGuid() : song.Id;
            await _songRepository.UpsertSongAsync(new Song
            {
                Id = songId,
                UserId = effectiveUserId,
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
                    Id = f.Id == Guid.Empty ? Guid.NewGuid() : f.Id,
                    SongId = songId,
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
            }, cancellationToken);
            count++;
        }

        return count;
    }

    private async Task<int> RestoreSessionsAsync(
        List<PracticeSession> sessions,
        Guid effectiveUserId,
        CancellationToken cancellationToken)
    {
        if (sessions.Count == 0)
        {
            return 0;
        }

        var existingIds = (await _dbContext.PracticeSessions
                .AsNoTracking()
                .Select(s => s.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var added = 0;
        foreach (var session in sessions)
        {
            var id = session.Id == Guid.Empty ? Guid.NewGuid() : session.Id;
            if (!existingIds.Add(id))
            {
                continue;
            }

            _dbContext.PracticeSessions.Add(new PracticeSession
            {
                Id = id,
                UserId = effectiveUserId,
                ModuleType = session.ModuleType,
                ModeName = session.ModeName,
                StartedAtUtc = session.StartedAtUtc,
                EndedAtUtc = session.EndedAtUtc,
                ActiveDurationSeconds = session.ActiveDurationSeconds,
                TotalAttempts = session.TotalAttempts,
                SuccessfulAttempts = session.SuccessfulAttempts,
                PracticePlanId = session.PracticePlanId,
                Notes = session.Notes
            });
            added++;
        }

        if (added > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return added;
    }

    private async Task<int> RestorePlansAsync(
        List<PracticePlan> plans,
        Guid effectiveUserId,
        CancellationToken cancellationToken)
    {
        if (plans.Count == 0)
        {
            return 0;
        }

        var existingIds = (await _dbContext.PracticePlans
                .AsNoTracking()
                .Select(p => p.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var added = 0;
        foreach (var plan in plans)
        {
            var id = plan.Id == Guid.Empty ? Guid.NewGuid() : plan.Id;
            if (!existingIds.Add(id))
            {
                continue;
            }

            _dbContext.PracticePlans.Add(new PracticePlan
            {
                Id = id,
                UserId = effectiveUserId,
                PlanDate = plan.PlanDate,
                PlannedDurationMinutes = plan.PlannedDurationMinutes,
                Status = plan.Status,
                Blocks = plan.Blocks.Select(b => new PracticePlanBlock
                {
                    Id = b.Id,
                    OrderIndex = b.OrderIndex,
                    ModuleType = b.ModuleType,
                    Title = b.Title,
                    Description = b.Description,
                    DurationMinutes = b.DurationMinutes,
                    TargetItemIds = [.. b.TargetItemIds],
                    TargetSongId = b.TargetSongId,
                    TargetSongSectionId = b.TargetSongSectionId,
                    IsCompleted = b.IsCompleted,
                    IsSkipped = b.IsSkipped
                }).ToList(),
                CreatedAtUtc = plan.CreatedAtUtc,
                CompletedAtUtc = plan.CompletedAtUtc
            });
            added++;
        }

        if (added > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return added;
    }

    private static List<PracticeAttempt> PrepareAttemptsForImport(
        List<PracticeAttempt> attempts,
        Guid effectiveUserId) =>
        attempts.Select(a => new PracticeAttempt
        {
            Id = a.Id == Guid.Empty ? Guid.NewGuid() : a.Id,
            UserId = effectiveUserId,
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
            IsSynced = a.IsSynced,
            SyncedAtUtc = a.SyncedAtUtc
        }).ToList();

    private async Task PreserveUserOverridesAndRecalculateAsync(
        VoidGuitarBackupPackage package,
        Guid effectiveUserId,
        CancellationToken cancellationToken)
    {
        // Seed skipped theory topics & excluded/prioritized chord flags before RecalculateAggregatesAsync
        foreach (var chordSkill in package.ChordSkills.Where(s => s.IsExcluded || s.ManualPriority != 0))
        {
            var existing = await _dbContext.ChordSkills
                .FirstOrDefaultAsync(s => s.UserId == effectiveUserId && s.ChordId == chordSkill.ChordId, cancellationToken);
            if (existing is null)
            {
                _dbContext.ChordSkills.Add(new ChordSkill
                {
                    Id = chordSkill.Id == Guid.Empty ? Guid.NewGuid() : chordSkill.Id,
                    UserId = effectiveUserId,
                    ChordId = chordSkill.ChordId,
                    IsExcluded = chordSkill.IsExcluded,
                    ManualPriority = chordSkill.ManualPriority
                });
            }
            else
            {
                existing.IsExcluded = existing.IsExcluded || chordSkill.IsExcluded;
                existing.ManualPriority = Math.Max(existing.ManualPriority, chordSkill.ManualPriority);
            }
        }

        foreach (var theorySkill in package.TheorySkills.Where(s => s.Status == TheoryTopicStatus.Skipped))
        {
            var existing = await _dbContext.TheorySkills
                .FirstOrDefaultAsync(s => s.UserId == effectiveUserId && s.TheoryTopicId == theorySkill.TheoryTopicId, cancellationToken);
            if (existing is null)
            {
                _dbContext.TheorySkills.Add(new TheorySkill
                {
                    Id = theorySkill.Id == Guid.Empty ? Guid.NewGuid() : theorySkill.Id,
                    UserId = effectiveUserId,
                    TheoryTopicId = theorySkill.TheoryTopicId,
                    Status = TheoryTopicStatus.Skipped
                });
            }
        }

        if (_dbContext.ChangeTracker.HasChanges())
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        await _practiceRepository.RecalculateAggregatesAsync(effectiveUserId, cancellationToken);

        // Restore SRS metadata and manual status overrides from backup skills when consistent
        foreach (var backupChord in package.ChordSkills)
        {
            var current = await _dbContext.ChordSkills
                .FirstOrDefaultAsync(s => s.UserId == effectiveUserId && s.ChordId == backupChord.ChordId, cancellationToken);
            if (current is not null && current.TotalAttempts == backupChord.TotalAttempts)
            {
                current.RepetitionStage = backupChord.RepetitionStage;
                current.EaseFactor = backupChord.EaseFactor;
                current.IntervalDays = backupChord.IntervalDays;
                current.NextReviewAtUtc = backupChord.NextReviewAtUtc;
            }
        }

        foreach (var backupTrans in package.ChordTransitionSkills)
        {
            var current = await _dbContext.ChordTransitionSkills
                .FirstOrDefaultAsync(t =>
                    t.UserId == effectiveUserId &&
                    t.FromChordId == backupTrans.FromChordId &&
                    t.ToChordId == backupTrans.ToChordId,
                    cancellationToken);
            if (current is not null && current.TotalAttempts == backupTrans.TotalAttempts)
            {
                current.RepetitionStage = backupTrans.RepetitionStage;
                current.EaseFactor = backupTrans.EaseFactor;
                current.IntervalDays = backupTrans.IntervalDays;
                current.NextReviewAtUtc = backupTrans.NextReviewAtUtc;
            }
        }

        foreach (var backupTheory in package.TheorySkills)
        {
            var current = await _dbContext.TheorySkills
                .FirstOrDefaultAsync(s => s.UserId == effectiveUserId && s.TheoryTopicId == backupTheory.TheoryTopicId, cancellationToken);
            if (current is not null && current.TotalAttempts == backupTheory.TotalAttempts)
            {
                current.RepetitionStage = backupTheory.RepetitionStage;
                current.NextReviewAtUtc = backupTheory.NextReviewAtUtc;
            }
        }

        foreach (var backupEx in package.ExerciseProgresses)
        {
            var current = await _dbContext.ExerciseProgresses
                .FirstOrDefaultAsync(p => p.UserId == effectiveUserId && p.ExerciseId == backupEx.ExerciseId, cancellationToken);
            if (current is not null && current.TotalCompletions == backupEx.TotalCompletions && backupEx.CurrentWorkingBpm > 0)
            {
                current.CurrentWorkingBpm = backupEx.CurrentWorkingBpm;
            }
        }

        foreach (var backupSong in package.SongProgresses)
        {
            var current = await _dbContext.SongProgresses
                .FirstOrDefaultAsync(p => p.UserId == effectiveUserId && p.SongId == backupSong.SongId, cancellationToken);
            if (current is not null && backupSong.Status > current.Status)
            {
                current.Status = backupSong.Status;
            }
        }

        if (_dbContext.ChangeTracker.HasChanges())
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task WriteZipEntryAsync(
        ZipArchive archive,
        string entryName,
        string content,
        CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        await stream.WriteAsync(bytes, cancellationToken);
    }
}
