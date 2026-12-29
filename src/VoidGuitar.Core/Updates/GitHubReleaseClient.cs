using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VoidGuitar.Core.Updates;

public sealed partial class GitHubReleaseClient(HttpClient httpClient, AppUpdateOptions options)
{
    public const string ANDROID_ASSET_SUFFIX = "-android.apk";
    public const string WINDOWS_ASSET_SUFFIX = "-windows-setup.exe";

    private const int RELEASES_PER_PAGE = 30;
    private const int BUFFER_SIZE = 81920;
    private const int CHECK_TIMEOUT_SECONDS = 20;
    private const int DOWNLOAD_TIMEOUT_MINUTES = 15;
    private const int MAX_PROGRESS = 100;
    private const string SHA256_PREFIX = "sha256:";
    private sealed record ReleaseCache(EntityTagHeaderValue Tag, AvailableAppUpdate? Update);
    private volatile ReleaseCache? _cache;
    private readonly HttpClient _httpClient = httpClient;
    private readonly AppUpdateOptions _options = options;

    public async Task<AvailableAppUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        if (!_options.IsConfigured)
        {
            return null;
        }

        Version currentVersion = ParseVersion(_options.CurrentVersion)
            ?? throw new InvalidOperationException("Invalid application version.");
        if (!RepositoryPattern().IsMatch(_options.Repository))
        {
            throw new InvalidOperationException("Invalid GitHub repository.");
        }

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(CHECK_TIMEOUT_SECONDS));

        if (_options.VersionManifestUri is not null)
        {
            return await CheckViaManifestAsync(currentVersion, _options.VersionManifestUri, timeout.Token);
        }

        using HttpRequestMessage request = new(HttpMethod.Get,
            $"https://api.github.com/repos/{_options.Repository}/releases?per_page={RELEASES_PER_PAGE}");
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("VoidGuitar", currentVersion.ToString()));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        ReleaseCache? cached = _cache;
        if (cached is not null)
        {
            request.Headers.IfNoneMatch.Add(cached.Tag);
        }

        using HttpResponseMessage response = await _httpClient.SendAsync(request, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
        {
            return cached.Update;
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new HttpRequestException("Release repository not found or not public.", null, response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        List<ReleaseDto> releases = await JsonSerializer.DeserializeAsync(stream,
            ReleaseJsonContext.Default.ListReleaseDto, timeout.Token) ?? [];
        AvailableAppUpdate? best = null;
        Version bestVersion = currentVersion;
        foreach (ReleaseDto release in releases)
        {
            Version? version = ParseVersion(release.Tag);
            if (release.Draft || release.Prerelease || version is null || version <= bestVersion)
            {
                continue;
            }

            string expectedName = $"VoidGuitar-{release.Tag}{_options.AssetSuffix}";
            string expectedUrl = $"https://github.com/{_options.Repository}/releases/download/{Uri.EscapeDataString(release.Tag)}/{Uri.EscapeDataString(expectedName)}";
            AssetDto? asset = release.Assets.FirstOrDefault(candidate =>
                candidate.Name == expectedName && candidate.Url == expectedUrl && candidate.Size > 0);
            if (asset is null)
            {
                continue;
            }

            bestVersion = version;
            best = new AvailableAppUpdate(release.Tag, asset.Name, new Uri(asset.Url), asset.Size, asset.Digest);
        }

        _cache = response.Headers.ETag is { } tag ? new ReleaseCache(tag, best) : null;
        return best;
    }

    private async Task<AvailableAppUpdate?> CheckViaManifestAsync(
        Version currentVersion,
        Uri manifestUri,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage manifestRequest = new(HttpMethod.Get, manifestUri);
        manifestRequest.Headers.UserAgent.Add(new ProductInfoHeaderValue("VoidGuitar", currentVersion.ToString()));
        manifestRequest.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

        using HttpResponseMessage manifestResponse = await _httpClient.SendAsync(manifestRequest, cancellationToken);
        manifestResponse.EnsureSuccessStatusCode();

        await using Stream manifestStream = await manifestResponse.Content.ReadAsStreamAsync(cancellationToken);
        VersionManifestDto? manifest = await JsonSerializer.DeserializeAsync(
            manifestStream,
            ReleaseJsonContext.Default.VersionManifestDto,
            cancellationToken);

        if (manifest is null)
        {
            return null;
        }

        PlatformVersionDto? platform = _options.AssetSuffix switch
        {
            WINDOWS_ASSET_SUFFIX => manifest.Windows,
            ANDROID_ASSET_SUFFIX => manifest.Android,
            _ => null
        };

        string? versionText = !string.IsNullOrWhiteSpace(platform?.Version) ? platform.Version : manifest.Version;
        if (string.IsNullOrWhiteSpace(versionText))
        {
            return null;
        }

        Version? remoteVersion = ParseVersion(versionText);
        if (remoteVersion is null || remoteVersion <= currentVersion)
        {
            return null;
        }

        string? tagText = !string.IsNullOrWhiteSpace(platform?.Tag) ? platform.Tag : manifest.Tag;
        string tag = string.IsNullOrWhiteSpace(tagText) ? $"v{remoteVersion}" : tagText.Trim();
        using HttpRequestMessage releaseRequest = new(
            HttpMethod.Get,
            $"https://api.github.com/repos/{_options.Repository}/releases/tags/{Uri.EscapeDataString(tag)}");
        releaseRequest.Headers.UserAgent.Add(new ProductInfoHeaderValue("VoidGuitar", currentVersion.ToString()));
        releaseRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using HttpResponseMessage releaseResponse = await _httpClient.SendAsync(releaseRequest, cancellationToken);
        if (releaseResponse.StatusCode == HttpStatusCode.NotFound)
        {
            // Release tag might still be building in CI; treat as not yet ready.
            return null;
        }

        releaseResponse.EnsureSuccessStatusCode();
        await using Stream releaseStream = await releaseResponse.Content.ReadAsStreamAsync(cancellationToken);
        ReleaseDto? release = await JsonSerializer.DeserializeAsync(
            releaseStream,
            ReleaseJsonContext.Default.ReleaseDto,
            cancellationToken);

        if (release is null || release.Draft || release.Prerelease)
        {
            return null;
        }

        string expectedName = $"VoidGuitar-{release.Tag}{_options.AssetSuffix}";
        string expectedUrl = $"https://github.com/{_options.Repository}/releases/download/{Uri.EscapeDataString(release.Tag)}/{Uri.EscapeDataString(expectedName)}";
        AssetDto? asset = release.Assets.FirstOrDefault(candidate =>
            candidate.Name == expectedName && candidate.Url == expectedUrl && candidate.Size > 0);
        if (asset is null)
        {
            return null;
        }

        return new AvailableAppUpdate(release.Tag, asset.Name, new Uri(asset.Url), asset.Size, asset.Digest);
    }

    public async Task DownloadAsync(AvailableAppUpdate update, string destinationPath,
        Func<int, Task>? reportProgressAsync, CancellationToken cancellationToken)
    {
        string temporaryPath = destinationPath + ".download";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath))!);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(DOWNLOAD_TIMEOUT_MINUTES));
        try
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(update.DownloadUri,
                HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (Stream source = await response.Content.ReadAsStreamAsync(timeout.Token))
            await using (FileStream destination = File.Create(temporaryPath))
            {
                byte[] buffer = new byte[BUFFER_SIZE];
                long total = 0;
                int lastPercent = -1;
                int read;
                while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    total += read;
                    if (total > update.Size)
                    {
                        throw new InvalidDataException("Update exceeds the expected size.");
                    }

                    hash.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                    int percent = (int)(total * MAX_PROGRESS / update.Size);
                    if (percent != lastPercent && reportProgressAsync is not null)
                    {
                        lastPercent = percent;
                        await reportProgressAsync(percent);
                    }
                }

                if (total != update.Size)
                {
                    throw new InvalidDataException("Incomplete update download.");
                }
            }

            string digest = SHA256_PREFIX + Convert.ToHexString(hash.GetHashAndReset());
            if (update.Digest is not null && !string.Equals(update.Digest, digest, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Update checksum mismatch.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destinationPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private static Version? ParseVersion(string value)
    {
        Match match = VersionPattern().Match(value);
        return match.Success && Version.TryParse(match.Groups[1].Value, out Version? version) ? version : null;
    }

    [GeneratedRegex(@"^[vV]?((?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*))$")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")]
    private static partial Regex RepositoryPattern();

    private sealed record ReleaseDto(
        [property: JsonPropertyName("tag_name")] string Tag,
        [property: JsonPropertyName("draft")] bool Draft,
        [property: JsonPropertyName("prerelease")] bool Prerelease,
        [property: JsonPropertyName("assets")] List<AssetDto> Assets);

    private sealed record AssetDto(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string Url,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("digest")] string? Digest);

    private sealed record PlatformVersionDto(
        [property: JsonPropertyName("version")] string? Version,
        [property: JsonPropertyName("tag")] string? Tag);

    private sealed record VersionManifestDto(
        [property: JsonPropertyName("version")] string? Version,
        [property: JsonPropertyName("tag")] string? Tag,
        [property: JsonPropertyName("repository")] string? Repository,
        [property: JsonPropertyName("windows")] PlatformVersionDto? Windows,
        [property: JsonPropertyName("android")] PlatformVersionDto? Android);

    [JsonSerializable(typeof(List<ReleaseDto>))]
    [JsonSerializable(typeof(ReleaseDto))]
    [JsonSerializable(typeof(VersionManifestDto))]
    private sealed partial class ReleaseJsonContext : JsonSerializerContext;
}
