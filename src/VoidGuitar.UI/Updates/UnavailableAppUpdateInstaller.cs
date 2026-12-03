using VoidGuitar.Core.Interfaces;

namespace VoidGuitar.UI.Updates;

public sealed class UnavailableAppUpdateInstaller : IAppUpdateInstaller
{
    public string DownloadDirectory => string.Empty;

    public async Task<bool> EnsureCanInstallAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await Task.FromResult(false);
    }

    public async Task InstallAsync(string installerPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.CompletedTask;
        throw new PlatformNotSupportedException();
    }
}
