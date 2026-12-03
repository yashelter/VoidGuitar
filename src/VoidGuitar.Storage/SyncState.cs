namespace VoidGuitar.Storage;

/// <summary>
/// Synchronization status for locally persisted entities.
/// </summary>
public enum SyncState
{
    Pending = 0,
    Synced = 1,
    Conflict = 2,
    LocalOnly = 3
}

/// <summary>
/// Names of EF Core shadow properties configured on storage entities without modifying VoidGuitar.Core.
/// </summary>
public static class StorageShadowProperties
{
    public const string SyncState = "SyncState";
    public const string UpdatedAtUtc = "UpdatedAtUtc";
    public const string IsSynced = "IsSynced";
    public const string CustomTuningsJson = "CustomTuningsJson";
    public const string LastPullCursorTicks = "LastPullCursorTicks";
}

/// <summary>
/// Default identifiers for initial local offline-first bootstrapping.
/// </summary>
public static class StorageDefaults
{
    public static readonly Guid DefaultLocalUserId = new("00000000-0000-4000-8000-000000000001");
    public const string DefaultLocalDeviceId = "local-default";
}
