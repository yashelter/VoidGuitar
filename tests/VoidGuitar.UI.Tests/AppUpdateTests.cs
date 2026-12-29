using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Core.Interfaces;
using VoidGuitar.Core.Updates;
using VoidGuitar.UI.Components;
using VoidGuitar.Storage;
using VoidGuitar.UI.Updates;

namespace VoidGuitar.UI.Tests;

public sealed class AppUpdateTests
{
    private const string RELEASE_JSON = """
        [{"tag_name":"v1.1.0","draft":false,"prerelease":false,"assets":[{
          "name":"VoidGuitar-v1.1.0-android.apk","size":3,
          "browser_download_url":"https://github.com/owner/guitar/releases/download/v1.1.0/VoidGuitar-v1.1.0-android.apk"
        }]}]
        """;

    [Fact]
    public async Task StartupChecksAndInstallButtonDownloadsThenInvokesInstallerAsync()
    {
        await using BunitContext context = new();
        TestInstaller installer = new();
        context.Services.AddSingleton(new AppUpdateOptions("owner/guitar", "1.0.0", GitHubReleaseClient.ANDROID_ASSET_SUFFIX));
        context.Services.AddSingleton<IAppUpdateInstaller>(installer);
        context.Services.AddVoidGuitarUi();
        context.Services.AddHttpClient<GitHubReleaseClient>().ConfigurePrimaryHttpMessageHandler(() => new UpdateHandler());
        try
        {
            IRenderedComponent<AppUpdates> notice = context.Render<AppUpdates>(parameters => parameters.Add(component => component.Compact, true));
            notice.WaitForAssertion(() => Assert.Contains("Обновить до v1.1.0", notice.Markup));

            await notice.Find(".vg-btn-primary").ClickAsync(new());

            Assert.NotNull(installer.InstalledPath);
            Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(installer.InstalledPath));
            Assert.Contains("Завершите обновление", notice.Markup);
        }
        finally
        {
            File.Delete(Path.Combine(installer.DownloadDirectory, "VoidGuitar-v1.1.0-android.apk"));
            if (Directory.Exists(installer.DownloadDirectory))
            {
                Directory.Delete(installer.DownloadDirectory);
            }
        }
    }

    [Fact]
    public async Task MissingInstallPermissionShowsInstructionsWithoutDownloadingAsync()
    {
        await using BunitContext context = new();
        TestInstaller installer = new() { CanInstall = false };
        context.Services.AddSingleton(new AppUpdateOptions("owner/guitar", "1.0.0", GitHubReleaseClient.ANDROID_ASSET_SUFFIX));
        context.Services.AddSingleton<IAppUpdateInstaller>(installer);
        context.Services.AddVoidGuitarUi();
        context.Services.AddHttpClient<GitHubReleaseClient>().ConfigurePrimaryHttpMessageHandler(() => new UpdateHandler());
        IRenderedComponent<AppUpdates> notice = context.Render<AppUpdates>(parameters => parameters.Add(component => component.Compact, true));
        notice.WaitForAssertion(() => Assert.Contains("Обновить до v1.1.0", notice.Markup));

        await notice.Find(".vg-btn-primary").ClickAsync(new());

        Assert.Contains("Разрешите установку", notice.Markup);
        Assert.Null(installer.InstalledPath);
        Assert.False(Directory.Exists(installer.DownloadDirectory));
    }

    [Fact]
    public async Task UpdateClientWorksAlongsideScopedSyncClientAsync()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton(new AppUpdateOptions("owner/guitar", "1.0.0", GitHubReleaseClient.ANDROID_ASSET_SUFFIX));
        services.AddVoidGuitarUi();
        services.AddVoidGuitarSyncClient(new Uri("http://localhost:5000"));
        services.AddHttpClient<GitHubReleaseClient>().ConfigurePrimaryHttpMessageHandler(() => new UpdateHandler());
        await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        AppUpdateController controller = scope.ServiceProvider.GetRequiredService<AppUpdateController>();

        await controller.CheckAsync(CancellationToken.None);

        Assert.False(controller.HasError);
        Assert.Equal("v1.1.0", controller.AvailableUpdate?.Tag);
    }

    [Fact]
    public async Task VersionJsonManifest_SkipsReleasesApiWhenUpToDateAndResolvesWindowsInstallerWhenNewerAsync()
    {
        int releaseApiCalls = 0;
        var manifestUri = new Uri("https://raw.githubusercontent.com/owner/guitar/main/version.json");
        string manifestJson = """{"version":"1.2.0","tag":"v1.2.0","repository":"owner/guitar"}""";
        string tagReleaseJson = """
            {"tag_name":"v1.2.0","draft":false,"prerelease":false,"assets":[{
              "name":"VoidGuitar-v1.2.0-windows-setup.exe","size":4096,
              "browser_download_url":"https://github.com/owner/guitar/releases/download/v1.2.0/VoidGuitar-v1.2.0-windows-setup.exe"
            }]}
            """;

        using var httpClient = new HttpClient(new DelegateHandler(req =>
        {
            if (req.RequestUri == manifestUri)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(manifestJson) };
            }

            releaseApiCalls++;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(tagReleaseJson) };
        }));

        // Same version (1.2.0 == 1.2.0): must return null without touching api.github.com
        var upToDateClient = new GitHubReleaseClient(
            httpClient,
            new AppUpdateOptions("owner/guitar", "1.2.0", GitHubReleaseClient.WINDOWS_ASSET_SUFFIX, manifestUri));
        Assert.Null(await upToDateClient.CheckAsync(CancellationToken.None));
        Assert.Equal(0, releaseApiCalls);

        // Older local version (1.0.0 < 1.2.0): fetches tag release and returns Windows setup asset
        var outdatedClient = new GitHubReleaseClient(
            httpClient,
            new AppUpdateOptions("owner/guitar", "1.0.0", GitHubReleaseClient.WINDOWS_ASSET_SUFFIX, manifestUri));
        AvailableAppUpdate? update = await outdatedClient.CheckAsync(CancellationToken.None);
        Assert.NotNull(update);
        Assert.Equal("v1.2.0", update!.Tag);
        Assert.Equal("VoidGuitar-v1.2.0-windows-setup.exe", update.AssetName);
        Assert.Equal(1, releaseApiCalls);
    }

    [Fact]
    public async Task VersionJsonManifest_TracksWindowsAndAndroidChannelsIndependentlyAsync()
    {
        int releaseApiCalls = 0;
        var manifestUri = new Uri("https://raw.githubusercontent.com/owner/guitar/main/version.json");
        string manifestJson = """
            {
              "repository": "owner/guitar",
              "windows": { "version": "1.6.1", "tag": "v1.6.1" },
              "android": { "version": "1.6.2", "tag": "v1.6.2" }
            }
            """;

        using var httpClient = new HttpClient(new DelegateHandler(req =>
        {
            if (req.RequestUri == manifestUri)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(manifestJson) };
            }

            releaseApiCalls++;
            if (req.RequestUri?.AbsolutePath.EndsWith("/tags/v1.6.1", StringComparison.Ordinal) == true)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {"tag_name":"v1.6.1","draft":false,"prerelease":false,"assets":[{
                          "name":"VoidGuitar-v1.6.1-windows-setup.exe","size":4096,
                          "browser_download_url":"https://github.com/owner/guitar/releases/download/v1.6.1/VoidGuitar-v1.6.1-windows-setup.exe"
                        }]}
                        """)
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"tag_name":"v1.6.2","draft":false,"prerelease":false,"assets":[{
                      "name":"VoidGuitar-v1.6.2-android.apk","size":2048,
                      "browser_download_url":"https://github.com/owner/guitar/releases/download/v1.6.2/VoidGuitar-v1.6.2-android.apk"
                    }]}
                    """)
            };
        }));

        // Windows already on 1.6.1 must NOT call GitHub Releases API even though Android is 1.6.2
        var winUpToDate = new GitHubReleaseClient(
            httpClient,
            new AppUpdateOptions("owner/guitar", "1.6.1", GitHubReleaseClient.WINDOWS_ASSET_SUFFIX, manifestUri));
        Assert.Null(await winUpToDate.CheckAsync(CancellationToken.None));
        Assert.Equal(0, releaseApiCalls);

        // Windows on 1.6.0 updates to v1.6.1 (skipping Android-only v1.6.2!)
        var winOutdated = new GitHubReleaseClient(
            httpClient,
            new AppUpdateOptions("owner/guitar", "1.6.0", GitHubReleaseClient.WINDOWS_ASSET_SUFFIX, manifestUri));
        AvailableAppUpdate? winUpdate = await winOutdated.CheckAsync(CancellationToken.None);
        Assert.NotNull(winUpdate);
        Assert.Equal("v1.6.1", winUpdate!.Tag);
        Assert.Equal("VoidGuitar-v1.6.1-windows-setup.exe", winUpdate.AssetName);

        // Android on 1.6.1 updates to v1.6.2
        var androidOutdated = new GitHubReleaseClient(
            httpClient,
            new AppUpdateOptions("owner/guitar", "1.6.1", GitHubReleaseClient.ANDROID_ASSET_SUFFIX, manifestUri));
        AvailableAppUpdate? androidUpdate = await androidOutdated.CheckAsync(CancellationToken.None);
        Assert.NotNull(androidUpdate);
        Assert.Equal("v1.6.2", androidUpdate!.Tag);
        Assert.Equal("VoidGuitar-v1.6.2-android.apk", androidUpdate.AssetName);
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class TestInstaller : IAppUpdateInstaller
    {
        public string DownloadDirectory { get; } = Path.Combine(Path.GetTempPath(), $"voidguitar-install-{Guid.NewGuid():N}");
        public bool CanInstall { get; init; } = true;
        public string? InstalledPath { get; private set; }

        public async Task<bool> EnsureCanInstallAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await Task.FromResult(CanInstall);
        }

        public async Task InstallAsync(string installerPath, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            InstalledPath = installerPath;
            await Task.CompletedTask;
        }
    }

    private sealed class UpdateHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            HttpContent content = request.RequestUri?.Host == "api.github.com"
                ? new StringContent(RELEASE_JSON)
                : new ByteArrayContent([1, 2, 3]);
            return await Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
