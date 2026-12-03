namespace VoidGuitar.Storage.Sync;

/// <summary>
/// Transport client for authentication and incremental push/pull synchronization with VoidGuitar.Server.
/// </summary>
public interface ISyncClient
{
    Task<AuthResponse> RegisterAsync(AuthRegisterRequest request, CancellationToken cancellationToken = default);
    Task<AuthResponse> LoginAsync(AuthLoginRequest request, CancellationToken cancellationToken = default);
    Task<SyncPushResponse> PushAsync(SyncPushRequest request, string accessToken, CancellationToken cancellationToken = default);
    Task<SyncPullResponse> PullAsync(long sinceCursorTicks, string accessToken, CancellationToken cancellationToken = default);
}
