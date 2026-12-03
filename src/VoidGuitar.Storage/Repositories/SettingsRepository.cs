using Microsoft.EntityFrameworkCore;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Music;
using VoidGuitar.Storage.Serialization;

namespace VoidGuitar.Storage.Repositories;

public sealed class SettingsRepository : ISettingsRepository
{
    private readonly VoidGuitarDbContext _dbContext;

    public SettingsRepository(VoidGuitarDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<User?> GetUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

    public async Task<User> GetDefaultUserAsync(CancellationToken cancellationToken = default)
    {
        var user = await _dbContext.Users
            .AsNoTracking()
            .OrderBy(u => u.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        if (user is not null)
        {
            return user;
        }

        var now = DateTimeOffset.UtcNow;
        user = new User
        {
            Id = StorageDefaults.DefaultLocalUserId,
            DisplayName = "Гитарист",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _dbContext.Users.Add(user);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return user;
    }

    public async Task<User> UpsertUserAsync(User user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (user.Id == Guid.Empty)
        {
            user.Id = Guid.NewGuid();
        }

        var existing = await _dbContext.Users
            .FirstOrDefaultAsync(u => u.Id == user.Id, cancellationToken);

        if (existing is null)
        {
            if (user.CreatedAtUtc == default)
            {
                user.CreatedAtUtc = DateTimeOffset.UtcNow;
            }
            user.UpdatedAtUtc = DateTimeOffset.UtcNow;
            _dbContext.Users.Add(user);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return user;
        }

        existing.DisplayName = user.DisplayName;
        existing.Email = user.Email;
        existing.ExternalAuthId = user.ExternalAuthId;
        existing.LastSyncedAtUtc = user.LastSyncedAtUtc;
        existing.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<UserSettings> GetUserSettingsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var existing = await _dbContext.UserSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);

        if (existing is not null)
        {
            return existing;
        }

        var created = new UserSettings
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
        _dbContext.UserSettings.Add(created);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return created;
    }

    public async Task<UserSettings> SaveUserSettingsAsync(
        UserSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var existing = await _dbContext.UserSettings
            .FirstOrDefaultAsync(s => s.UserId == settings.UserId, cancellationToken);

        if (existing is null)
        {
            if (settings.Id == Guid.Empty)
            {
                settings.Id = Guid.NewGuid();
            }

            settings.UpdatedAtUtc = DateTimeOffset.UtcNow;
            _dbContext.UserSettings.Add(settings);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return settings;
        }

        existing.Theme = settings.Theme;
        existing.GuitarType = settings.GuitarType;
        existing.ActiveTuningId = settings.ActiveTuningId;
        existing.CapoFret = settings.CapoFret;
        existing.DiagramOrientation = settings.DiagramOrientation;
        existing.ShowNoteNamesInDiagrams = settings.ShowNoteNamesInDiagrams;
        existing.DailyGoalMinutes = settings.DailyGoalMinutes;
        existing.AdaptiveModeEnabled = settings.AdaptiveModeEnabled;
        existing.AutoAdjustBpmInTransitions = settings.AutoAdjustBpmInTransitions;
        existing.DefaultVerificationMode = settings.DefaultVerificationMode;
        existing.DefaultTargetBpm = settings.DefaultTargetBpm;
        existing.ExcludedChordIds = [.. settings.ExcludedChordIds];
        existing.PrioritizedChordIds = [.. settings.PrioritizedChordIds];
        existing.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<DeviceSettings> GetDeviceSettingsAsync(
        Guid userId,
        string? deviceId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedDeviceId = string.IsNullOrWhiteSpace(deviceId)
            ? StorageDefaults.DefaultLocalDeviceId
            : deviceId.Trim();

        var existing = await _dbContext.DeviceSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(
                d => d.UserId == userId && d.DeviceId == resolvedDeviceId,
                cancellationToken);

        if (existing is not null)
        {
            return existing;
        }

        var created = new DeviceSettings
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            DeviceId = resolvedDeviceId,
            DeviceName = string.IsNullOrWhiteSpace(Environment.MachineName)
                ? "Local Device"
                : Environment.MachineName,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
        _dbContext.DeviceSettings.Add(created);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return created;
    }

    public async Task<DeviceSettings> SaveDeviceSettingsAsync(
        DeviceSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (string.IsNullOrWhiteSpace(settings.DeviceId))
        {
            settings.DeviceId = StorageDefaults.DefaultLocalDeviceId;
        }

        var existing = await _dbContext.DeviceSettings
            .FirstOrDefaultAsync(
                d => d.UserId == settings.UserId && d.DeviceId == settings.DeviceId,
                cancellationToken);

        if (existing is null)
        {
            if (settings.Id == Guid.Empty)
            {
                settings.Id = Guid.NewGuid();
            }

            settings.UpdatedAtUtc = DateTimeOffset.UtcNow;
            _dbContext.DeviceSettings.Add(settings);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return settings;
        }

        existing.DeviceName = settings.DeviceName;
        existing.InputMode = settings.InputMode;
        existing.PreferredInputDeviceId = settings.PreferredInputDeviceId;
        existing.PreferredOutputDeviceId = settings.PreferredOutputDeviceId;
        existing.NoiseFloorDb = settings.NoiseFloorDb;
        existing.NoiseGateMarginDb = settings.NoiseGateMarginDb;
        existing.OnsetSensitivity = settings.OnsetSensitivity;
        existing.ConfidenceThreshold = settings.ConfidenceThreshold;
        existing.MeasuredLatencyMs = settings.MeasuredLatencyMs;
        existing.DspWindowCompensationMs = settings.DspWindowCompensationMs;
        existing.UseHeadphoneMode = settings.UseHeadphoneMode;
        existing.LastCalibratedAtUtc = settings.LastCalibratedAtUtc;
        existing.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<IReadOnlyList<Tuning>> GetCustomTuningsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var json = await _dbContext.UserSettings
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => EF.Property<string?>(s, StorageShadowProperties.CustomTuningsJson))
            .FirstOrDefaultAsync(cancellationToken);

        return TuningJsonSerializer.DeserializeTuningList(json);
    }

    public async Task SaveCustomTuningAsync(
        Guid userId,
        Tuning tuning,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        if (string.IsNullOrWhiteSpace(tuning.Id))
        {
            throw new ArgumentException("Custom tuning must have a non-empty Id.", nameof(tuning));
        }

        var entity = await _dbContext.UserSettings
            .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);

        if (entity is null)
        {
            entity = new UserSettings
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _dbContext.UserSettings.Add(entity);
        }

        var entry = _dbContext.Entry(entity);
        var currentJson = entry.Property<string?>(StorageShadowProperties.CustomTuningsJson).CurrentValue;
        var list = TuningJsonSerializer.DeserializeTuningList(currentJson);

        var idx = list.FindIndex(t => string.Equals(t.Id, tuning.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            list[idx] = tuning;
        }
        else
        {
            list.Add(tuning);
        }

        entry.Property<string?>(StorageShadowProperties.CustomTuningsJson).CurrentValue =
            TuningJsonSerializer.SerializeTuningList(list);
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
