namespace VoidGuitar.Core.Interfaces;

public interface IAppUpdateInstaller
{
    string DownloadDirectory { get; }
    Task<bool> EnsureCanInstallAsync(CancellationToken cancellationToken);
    Task InstallAsync(string installerPath, CancellationToken cancellationToken);
}
