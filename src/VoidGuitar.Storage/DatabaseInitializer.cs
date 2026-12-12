using Microsoft.EntityFrameworkCore;
using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;

namespace VoidGuitar.Storage;

/// <summary>
/// Creates the SQLite database schema and idempotently seeds starter catalogs and local user defaults.
/// </summary>
public sealed class DatabaseInitializer
{
    private readonly VoidGuitarDbContext _dbContext;

    public DatabaseInitializer(VoidGuitarDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        await _dbContext.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
        await _dbContext.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=30000;", cancellationToken);
        await _dbContext.Database.MigrateAsync(cancellationToken);

        await SeedChordsAsync(cancellationToken);
        await SeedTheoryTopicsAsync(cancellationToken);
        await SeedExercisesAsync(cancellationToken);
        await SeedLocalUserDefaultsAsync(cancellationToken);

        if (_dbContext.ChangeTracker.HasChanges())
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task SeedChordsAsync(CancellationToken cancellationToken)
    {
        var existingChordIds = (await _dbContext.Chords
                .AsNoTracking()
                .Select(c => c.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var existingShapeIds = (await _dbContext.ChordShapes
                .AsNoTracking()
                .Select(s => s.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = DateTimeOffset.UtcNow;

        foreach (var template in DefaultChordCatalog.All)
        {
            if (!existingChordIds.Contains(template.Id))
            {
                var clonedChord = CloneChord(template, existingShapeIds);
                var entry = _dbContext.Chords.Add(clonedChord);
                MarkCatalogEntrySynced(entry, now);

                foreach (var shape in clonedChord.Shapes)
                {
                    existingShapeIds.Add(shape.Id);
                    var shapeEntry = _dbContext.Entry(shape);
                    MarkCatalogEntrySynced(shapeEntry, now);
                }

                existingChordIds.Add(clonedChord.Id);
            }
            else
            {
                foreach (var shapeTemplate in template.Shapes)
                {
                    if (existingShapeIds.Contains(shapeTemplate.Id))
                    {
                        continue;
                    }

                    var clonedShape = CloneShape(shapeTemplate);
                    var shapeEntry = _dbContext.ChordShapes.Add(clonedShape);
                    MarkCatalogEntrySynced(shapeEntry, now);
                    existingShapeIds.Add(clonedShape.Id);
                }
            }
        }
    }

    private async Task SeedTheoryTopicsAsync(CancellationToken cancellationToken)
    {
        var existingTopicIds = (await _dbContext.TheoryTopics
                .AsNoTracking()
                .Select(t => t.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = DateTimeOffset.UtcNow;

        foreach (var template in DefaultTheoryCatalog.All)
        {
            if (existingTopicIds.Contains(template.Id))
            {
                continue;
            }

            var cloned = CloneTheoryTopic(template);
            var entry = _dbContext.TheoryTopics.Add(cloned);
            MarkCatalogEntrySynced(entry, now);
            existingTopicIds.Add(cloned.Id);
        }
    }

    private async Task SeedExercisesAsync(CancellationToken cancellationToken)
    {
        var existingExerciseIds = (await _dbContext.Exercises
                .AsNoTracking()
                .Select(e => e.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = DateTimeOffset.UtcNow;

        foreach (var template in DefaultExerciseCatalog.All)
        {
            if (existingExerciseIds.Contains(template.Id))
            {
                continue;
            }

            var cloned = CloneExercise(template);
            var entry = _dbContext.Exercises.Add(cloned);
            MarkCatalogEntrySynced(entry, now);
            existingExerciseIds.Add(cloned.Id);
        }
    }

    private async Task SeedLocalUserDefaultsAsync(CancellationToken cancellationToken)
    {
        var existingUser = await _dbContext.Users
            .AsNoTracking()
            .OrderBy(u => u.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        Guid userId;

        if (existingUser is null)
        {
            userId = StorageDefaults.DefaultLocalUserId;
            var user = new User
            {
                Id = userId,
                DisplayName = "Гитарист",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            _dbContext.Users.Add(user);
        }
        else
        {
            userId = existingUser.Id;
        }

        var hasUserSettings = await _dbContext.UserSettings
            .AsNoTracking()
            .AnyAsync(s => s.UserId == userId, cancellationToken);

        if (!hasUserSettings)
        {
            var settingsEntry = _dbContext.UserSettings.Add(new UserSettings
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                UpdatedAtUtc = DateTimeOffset.UnixEpoch
            });
            settingsEntry.Property(StorageShadowProperties.IsSynced).CurrentValue = true;
            settingsEntry.Property(StorageShadowProperties.SyncState).CurrentValue = SyncState.LocalOnly;
        }

        var hasDeviceSettings = await _dbContext.DeviceSettings
            .AsNoTracking()
            .AnyAsync(d => d.UserId == userId, cancellationToken);

        if (!hasDeviceSettings)
        {
            _dbContext.DeviceSettings.Add(new DeviceSettings
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                DeviceId = StorageDefaults.DefaultLocalDeviceId,
                DeviceName = string.IsNullOrWhiteSpace(Environment.MachineName)
                    ? "Local Device"
                    : Environment.MachineName,
                UpdatedAtUtc = now
            });
        }
    }

    private static void MarkCatalogEntrySynced(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry,
        DateTimeOffset now)
    {
        entry.Property(StorageShadowProperties.UpdatedAtUtc).CurrentValue = now;
        entry.Property(StorageShadowProperties.IsSynced).CurrentValue = true;
        entry.Property(StorageShadowProperties.SyncState).CurrentValue = SyncState.LocalOnly;
    }

    private static Chord CloneChord(Chord source, HashSet<string> existingShapeIds) =>
        new()
        {
            Id = source.Id,
            Symbol = source.Symbol,
            RussianName = source.RussianName,
            EnglishName = source.EnglishName,
            Type = source.Type,
            RootNote = source.RootNote,
            Notes = [.. source.Notes],
            IntervalFormula = [.. source.IntervalFormula],
            Difficulty = source.Difficulty,
            IsCustom = source.IsCustom,
            SortOrder = source.SortOrder,
            Shapes = source.Shapes
                .Where(s => !existingShapeIds.Contains(s.Id))
                .Select(CloneShape)
                .ToList()
        };

    private static ChordShape CloneShape(ChordShape source) =>
        new()
        {
            Id = source.Id,
            ChordId = source.ChordId,
            Name = source.Name,
            VariantIndex = source.VariantIndex,
            StartingFret = source.StartingFret,
            IsBarre = source.IsBarre,
            Difficulty = source.Difficulty,
            Positions = [.. source.Positions],
            Barres = [.. source.Barres]
        };

    private static TheoryTopic CloneTheoryTopic(TheoryTopic source) =>
        new()
        {
            Id = source.Id,
            StageOrder = source.StageOrder,
            Category = source.Category,
            Title = source.Title,
            Description = source.Description,
            EstimatedMinutes = source.EstimatedMinutes,
            SupportedExerciseTypes = [.. source.SupportedExerciseTypes],
            PrerequisiteTopicId = source.PrerequisiteTopicId
        };

    private static Exercise CloneExercise(Exercise source) =>
        new()
        {
            Id = source.Id,
            Title = source.Title,
            Description = source.Description,
            Category = source.Category,
            Difficulty = source.Difficulty,
            RecommendedStartBpm = source.RecommendedStartBpm,
            TargetBpm = source.TargetBpm,
            RecommendedDurationSeconds = source.RecommendedDurationSeconds,
            TimeSignature = source.TimeSignature,
            PatternNotation = source.PatternNotation,
            Steps = [.. source.Steps],
            VerificationCriteria = source.VerificationCriteria,
            SortOrder = source.SortOrder
        };
}
