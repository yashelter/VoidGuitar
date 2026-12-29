#if VG_WINDOWS_TRAY
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using VoidGuitar.Core.Updates;

namespace VoidGuitar.Web.Desktop;

internal sealed class DesktopAppUpdater : IDisposable
{
    private const string DEFAULT_REPOSITORY = "yashelter/VoidGuitar";
    private const string DEFAULT_VERSION = "1.0.0";

    private readonly HttpClient _httpClient;
    private readonly GitHubReleaseClient _releaseClient;
    private readonly string _updatesDirectory;

    public DesktopAppUpdater(string dataDirectory)
    {
        (string version, string repository) = ReadLocalVersionManifest();
        CurrentVersion = version;
        Repository = repository;
        _updatesDirectory = Path.Combine(dataDirectory, "updates");

        var manifestUri = new Uri($"https://raw.githubusercontent.com/{repository}/main/version.json");
        var options = new AppUpdateOptions(
            repository,
            version,
            GitHubReleaseClient.WINDOWS_ASSET_SUFFIX,
            manifestUri);

        _httpClient = new HttpClient();
        _releaseClient = new GitHubReleaseClient(_httpClient, options);
    }

    public string CurrentVersion { get; }
    public string Repository { get; }

    public Task<AvailableAppUpdate?> CheckForUpdateAsync(CancellationToken cancellationToken) =>
        _releaseClient.CheckAsync(cancellationToken);

    public async Task<string> DownloadInstallerAsync(
        AvailableAppUpdate update,
        Func<int, Task>? reportProgressAsync,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_updatesDirectory);
        string destinationPath = Path.Combine(_updatesDirectory, update.AssetName);
        await _releaseClient.DownloadAsync(update, destinationPath, reportProgressAsync, cancellationToken);
        return destinationPath;
    }

    public static void LaunchInstaller(string installerPath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/SP- /SILENT /CLOSEAPPLICATIONS",
            UseShellExecute = true
        });
    }

    private static (string Version, string Repository) ReadLocalVersionManifest()
    {
        string manifestPath = Path.Combine(AppContext.BaseDirectory, "version.json");
        if (File.Exists(manifestPath))
        {
            try
            {
                string json = File.ReadAllText(manifestPath);
                LocalVersionManifest? manifest = JsonSerializer.Deserialize<LocalVersionManifest>(json);
                string? version = !string.IsNullOrWhiteSpace(manifest?.Windows?.Version)
                    ? manifest.Windows.Version
                    : manifest?.Version;
                if (manifest is not null && !string.IsNullOrWhiteSpace(version))
                {
                    string repo = string.IsNullOrWhiteSpace(manifest.Repository)
                        ? DEFAULT_REPOSITORY
                        : manifest.Repository.Trim();
                    return (version.Trim(), repo);
                }
            }
            catch
            {
                // Fall back to assembly version if version.json is unreadable.
            }
        }

        string? asmVersion = typeof(DesktopAppUpdater).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?.Split('+', '-')[0];
        return (string.IsNullOrWhiteSpace(asmVersion) ? DEFAULT_VERSION : asmVersion, DEFAULT_REPOSITORY);
    }

    public void Dispose() => _httpClient.Dispose();

    private sealed record PlatformVersion(
        [property: JsonPropertyName("version")] string? Version,
        [property: JsonPropertyName("tag")] string? Tag);

    private sealed record LocalVersionManifest(
        [property: JsonPropertyName("version")] string? Version,
        [property: JsonPropertyName("tag")] string? Tag,
        [property: JsonPropertyName("repository")] string? Repository,
        [property: JsonPropertyName("windows")] PlatformVersion? Windows);
}
#endif
