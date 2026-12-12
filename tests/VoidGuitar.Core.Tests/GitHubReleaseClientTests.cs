using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VoidGuitar.Core.Updates;

namespace VoidGuitar.Core.Tests;

public sealed class GitHubReleaseClientTests
{
    private const string REPOSITORY = "owner/guitar";
    private const string CURRENT_VERSION = "1.0.0";

    [Theory]
    [InlineData(GitHubReleaseClient.WINDOWS_ASSET_SUFFIX)]
    [InlineData(GitHubReleaseClient.ANDROID_ASSET_SUFFIX)]
    public async Task CheckAsync_PicksHighestReadyStableReleaseAsync(string suffix)
    {
        object[] releases =
        [
            Release("v1.1.0", suffix),
            Release("v1.4.0", suffix, draft: true),
            Release("v1.5.0", suffix, prerelease: true),
            Release("v1.3.0", suffix, withAsset: false),
            Release("v1.2.0", suffix),
            Release("v1.9.0-beta.1", suffix),
            Release("v1.10.0", suffix, urlRepository: "attacker/guitar")
        ];
        using HttpClient http = new(new ResponseHandler(JsonSerializer.SerializeToUtf8Bytes(releases)));
        GitHubReleaseClient client = new(http, new AppUpdateOptions(REPOSITORY, CURRENT_VERSION, suffix));

        AvailableAppUpdate? update = await client.CheckAsync(CancellationToken.None);

        Assert.NotNull(update);
        Assert.Equal("v1.2.0", update.Tag);
        Assert.EndsWith(suffix, update.AssetName);
    }

    [Theory]
    [InlineData("v0.9.0")]
    [InlineData("v1.0.0")]
    [InlineData("garbage")]
    public async Task CheckAsync_DoesNotOfferDowngradesOrInvalidTagsAsync(string tag)
    {
        using HttpClient http = new(new ResponseHandler(JsonSerializer.SerializeToUtf8Bytes(new[]
        {
            Release(tag, GitHubReleaseClient.ANDROID_ASSET_SUFFIX)
        })));
        GitHubReleaseClient client = new(http, new AppUpdateOptions(REPOSITORY, CURRENT_VERSION, GitHubReleaseClient.ANDROID_ASSET_SUFFIX));

        Assert.Null(await client.CheckAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task CheckAsync_ReportsApiErrorsAsync(HttpStatusCode status)
    {
        using HttpClient http = new(new ResponseHandler([], status));
        GitHubReleaseClient client = new(http, new AppUpdateOptions(REPOSITORY, CURRENT_VERSION, GitHubReleaseClient.ANDROID_ASSET_SUFFIX));

        await Assert.ThrowsAsync<HttpRequestException>(() => client.CheckAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task DownloadAsync_OnlyPromotesCompleteVerifiedFilesAsync(bool wrongSize, bool wrongHash)
    {
        byte[] content = Encoding.UTF8.GetBytes("signed installer bytes");
        string digest = "sha256:" + Convert.ToHexString(SHA256.HashData(content));
        AvailableAppUpdate update = new("v1.1.0", "update.apk", new Uri("https://github.com/download/update.apk"),
            content.Length + (wrongSize ? 1 : 0), wrongHash ? "sha256:bad" : digest);
        using HttpClient http = new(new ResponseHandler(content));
        GitHubReleaseClient client = new(http, new AppUpdateOptions(REPOSITORY, CURRENT_VERSION, GitHubReleaseClient.ANDROID_ASSET_SUFFIX));
        string path = Path.Combine(Path.GetTempPath(), $"voidguitar-update-{Guid.NewGuid():N}.apk");
        try
        {
            if (wrongSize || wrongHash)
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(update, path, null, CancellationToken.None));
                Assert.False(File.Exists(path));
            }
            else
            {
                List<int> progress = [];
                await client.DownloadAsync(update, path, percent =>
                {
                    progress.Add(percent);
                    return Task.CompletedTask;
                }, CancellationToken.None);
                Assert.Equal(content, await File.ReadAllBytesAsync(path));
                Assert.Equal(100, progress[^1]);
            }

            Assert.False(File.Exists(path + ".download"));
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".download");
        }
    }

    [Fact]
    public async Task DownloadAsync_CancellationRemovesPartialFileAsync()
    {
        byte[] content = [1, 2, 3];
        using HttpClient http = new(new ResponseHandler(content));
        GitHubReleaseClient client = new(http, new AppUpdateOptions(REPOSITORY, CURRENT_VERSION, GitHubReleaseClient.ANDROID_ASSET_SUFFIX));
        AvailableAppUpdate update = new("v1.1.0", "update.apk", new Uri("https://github.com/download/update.apk"), content.Length, null);
        using CancellationTokenSource cancellation = new();
        string path = Path.Combine(Path.GetTempPath(), $"voidguitar-cancel-{Guid.NewGuid():N}.apk");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DownloadAsync(update, path, percent =>
        {
            cancellation.Cancel();
            return Task.CompletedTask;
        }, cancellation.Token));

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".download"));
    }

    [Fact]
    public async Task CheckAsync_ReusesCachedReleaseOnNotModifiedAsync()
    {
        const string SUFFIX = GitHubReleaseClient.ANDROID_ASSET_SUFFIX;
        using HttpClient http = new(new ConditionalHandler());
        GitHubReleaseClient client = new(http, new AppUpdateOptions(REPOSITORY, CURRENT_VERSION, SUFFIX));
        AvailableAppUpdate? update = await client.CheckAsync(CancellationToken.None);
        Assert.NotNull(update);
        Assert.Same(update, await client.CheckAsync(CancellationToken.None));
    }

    private sealed class ConditionalHandler : HttpMessageHandler
    {
        private const string TAG = "\"stable\"";
        private bool _sent;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_sent)
            {
                Assert.Equal(TAG, Assert.Single(request.Headers.IfNoneMatch).Tag);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
            }

            _sent = true;
            object[] releases = [Release("v1.1.0", GitHubReleaseClient.ANDROID_ASSET_SUFFIX)];
            HttpResponseMessage response = new(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(releases))
            };
            response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(TAG);
            return Task.FromResult(response);
        }
    }

    private static object Release(string tag, string suffix, bool draft = false, bool prerelease = false,
        bool withAsset = true, string urlRepository = REPOSITORY)
    {
        string prefix = suffix == GitHubReleaseClient.WINDOWS_ASSET_SUFFIX ? "VoidGuitarSetup-" : "VoidGuitar-";
        string name = prefix + tag + suffix;
        return new
        {
            tag_name = tag,
            draft,
            prerelease,
            assets = withAsset ? new[] { new { name, browser_download_url = $"https://github.com/{urlRepository}/releases/download/{tag}/{name}", size = 123 } } : []
        };
    }

    private sealed class ResponseHandler(byte[] content, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        private readonly byte[] _content = content;
        private readonly HttpStatusCode _status = status;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await Task.FromResult(new HttpResponseMessage(_status) { Content = new ByteArrayContent(_content) });
        }
    }
}
