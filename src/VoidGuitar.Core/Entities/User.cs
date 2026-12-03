namespace VoidGuitar.Core.Entities;

/// <summary>
/// Learner profile entity.
/// </summary>
public sealed class User
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = "Гитарист";
    public string? Email { get; set; }
    public string? ExternalAuthId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSyncedAtUtc { get; set; }
}
