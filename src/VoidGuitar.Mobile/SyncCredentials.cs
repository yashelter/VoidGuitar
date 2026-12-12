using System.Text.Json;
using Microsoft.Maui.Storage;
using VoidGuitar.UI.Interfaces;

namespace VoidGuitar.Mobile;

internal sealed class SyncCredentials : ISyncCredentials
{
    private static string Key(Guid userId) => $"voidguitar.sync.{userId:N}";

    public async Task<SyncConnection?> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? value = await SecureStorage.Default.GetAsync(Key(userId));
        return value is null ? null : JsonSerializer.Deserialize<SyncConnection>(value);
    }

    public async Task SaveAsync(Guid userId, SyncConnection? connection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (connection is null)
        {
            SecureStorage.Default.Remove(Key(userId));
            return;
        }

        await SecureStorage.Default.SetAsync(Key(userId), JsonSerializer.Serialize(connection));
    }
}
