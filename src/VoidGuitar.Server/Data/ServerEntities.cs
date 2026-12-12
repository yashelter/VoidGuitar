namespace VoidGuitar.Server.Data;

/// <summary>
/// Server-side authentication account for cloud backup and multi-device synchronization.
/// </summary>
public sealed class ServerUserAccount
{
    public Guid Id { get; set; }
    public Guid TokenVersion { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Tombstone tracking deleted songs across sync cursors.
/// </summary>
public sealed class ServerDeletedSong
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid SongId { get; set; }
    public long ServerSyncTicks { get; set; }
}

/// <summary>
/// Per-user custom chord record isolated by <see cref="UserId"/> to prevent ID collisions across accounts.
/// </summary>
public sealed class ServerCustomChord
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string ChordId { get; set; } = string.Empty;
    public string ChordJson { get; set; } = string.Empty;
    public long ServerSyncTicks { get; set; }
}

public sealed class PracticeRecord
{
    public Guid UserId { get; set; }
    public Guid Id { get; set; }
    public int Kind { get; set; }
    public string Payload { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long ServerSyncTicks { get; set; }
}
