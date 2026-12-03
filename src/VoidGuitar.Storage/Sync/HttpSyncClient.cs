using System.Net.Http.Headers;
using System.Net.Http.Json;
using VoidGuitar.Storage.Serialization;

namespace VoidGuitar.Storage.Sync;

/// <summary>
/// Default HTTP JSON implementation of <see cref="ISyncClient"/> backed by <see cref="HttpClient"/>.
/// </summary>
public sealed class HttpSyncClient : ISyncClient
{
    private readonly HttpClient _httpClient;

    public HttpSyncClient(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<AuthResponse> RegisterAsync(
        AuthRegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await _httpClient.PostAsJsonAsync(
            "api/auth/register",
            request,
            StorageJsonOptions.Default,
            cancellationToken);

        await EnsureSuccessAsync(response, cancellationToken);
        return (await response.Content.ReadFromJsonAsync<AuthResponse>(StorageJsonOptions.Default, cancellationToken))
            ?? throw new InvalidOperationException("Server returned empty register response.");
    }

    public async Task<AuthResponse> LoginAsync(
        AuthLoginRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await _httpClient.PostAsJsonAsync(
            "api/auth/login",
            request,
            StorageJsonOptions.Default,
            cancellationToken);

        await EnsureSuccessAsync(response, cancellationToken);
        return (await response.Content.ReadFromJsonAsync<AuthResponse>(StorageJsonOptions.Default, cancellationToken))
            ?? throw new InvalidOperationException("Server returned empty login response.");
    }

    public async Task<SyncPushResponse> PushAsync(
        SyncPushRequest request,
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        using var message = new HttpRequestMessage(HttpMethod.Post, "api/sync/push")
        {
            Content = JsonContent.Create(request, options: StorageJsonOptions.Default)
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _httpClient.SendAsync(message, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        return (await response.Content.ReadFromJsonAsync<SyncPushResponse>(StorageJsonOptions.Default, cancellationToken))
            ?? throw new InvalidOperationException("Server returned empty sync push response.");
    }

    public async Task<SyncPullResponse> PullAsync(
        long sinceCursorTicks,
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        using var message = new HttpRequestMessage(HttpMethod.Get, $"api/sync/pull?since={sinceCursorTicks}");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _httpClient.SendAsync(message, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        return (await response.Content.ReadFromJsonAsync<SyncPullResponse>(StorageJsonOptions.Default, cancellationToken))
            ?? throw new InvalidOperationException("Server returned empty sync pull response.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new HttpRequestException(
            $"Sync server returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}",
            inner: null,
            statusCode: response.StatusCode);
    }
}
