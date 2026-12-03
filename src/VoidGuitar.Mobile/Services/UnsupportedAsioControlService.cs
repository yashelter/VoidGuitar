using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Mobile.Services;

/// <summary>
/// No-op <see cref="IAsioControlService"/> implementation for non-Windows platforms (Android, iOS, MacCatalyst).
/// </summary>
public sealed class UnsupportedAsioControlService : IAsioControlService
{
    public bool IsAsioSupported => false;

    public IReadOnlyList<string> GetDriverNames() => Array.Empty<string>();

    public Task<bool> ShowControlPanelAsync(string? driverNameOrDeviceId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
