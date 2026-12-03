namespace VoidGuitar.Storage.Sync;

/// <summary>
/// Offline-first synchronization coordinator that queues local changes, pushes batches idempotently,
/// pulls cross-device deltas, and preserves device-local <see cref="Core.Entities.DeviceSettings"/>.
/// </summary>
public interface ISyncAgentService
{
    Task<SyncResult> SynchronizeAsync(
        Guid localUserId,
        string? accessToken,
        string? deviceId = null,
        CancellationToken cancellationToken = default);
}
