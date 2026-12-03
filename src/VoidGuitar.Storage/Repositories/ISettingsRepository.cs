using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Storage.Repositories;

/// <summary>
/// Repository for local user profile, cross-device learning preferences, hardware-local calibration settings, and custom tunings.
/// </summary>
public interface ISettingsRepository
{
    Task<User?> GetUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<User> GetDefaultUserAsync(CancellationToken cancellationToken = default);
    Task<User> UpsertUserAsync(User user, CancellationToken cancellationToken = default);

    Task<UserSettings> GetUserSettingsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<UserSettings> SaveUserSettingsAsync(UserSettings settings, CancellationToken cancellationToken = default);

    Task<DeviceSettings> GetDeviceSettingsAsync(
        Guid userId,
        string? deviceId = null,
        CancellationToken cancellationToken = default);
    Task<DeviceSettings> SaveDeviceSettingsAsync(DeviceSettings settings, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Tuning>> GetCustomTuningsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task SaveCustomTuningAsync(Guid userId, Tuning tuning, CancellationToken cancellationToken = default);
}
