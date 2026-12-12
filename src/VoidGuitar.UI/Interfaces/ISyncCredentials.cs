namespace VoidGuitar.UI.Interfaces;

public sealed record SyncConnection(string ServerUrl, string AccessToken);

public interface ISyncCredentials
{
    Task<SyncConnection?> LoadAsync(Guid userId, CancellationToken cancellationToken);
    Task SaveAsync(Guid userId, SyncConnection? connection, CancellationToken cancellationToken);
}
