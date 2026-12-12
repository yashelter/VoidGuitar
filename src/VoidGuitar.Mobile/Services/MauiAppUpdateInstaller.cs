using System.Diagnostics;
using VoidGuitar.Core.Interfaces;

namespace VoidGuitar.Mobile.Services;

public sealed class MauiAppUpdateInstaller : IAppUpdateInstaller
{
    private const string APK_CONTENT_TYPE = "application/vnd.android.package-archive";

    public MauiAppUpdateInstaller()
    {
        if (!Directory.Exists(DownloadDirectory))
        {
            return;
        }

        try
        {
            foreach (string file in Directory.EnumerateFiles(DownloadDirectory, "VoidGuitar*"))
            {
                if (Path.GetExtension(file) is ".apk" or ".exe" or ".download")
                {
                    File.Delete(file);
                }
            }
        }
        catch (IOException)
        {
            // The Windows installer may still hold the previous download during startup.
        }
        catch (UnauthorizedAccessException)
        {
            // Cache cleanup must not prevent startup.
        }
    }

    public string DownloadDirectory => Path.Combine(FileSystem.CacheDirectory, "updates");

    public async Task<bool> EnsureCanInstallAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
#if ANDROID
        return await MainThread.InvokeOnMainThreadAsync(() =>
        {
            global::Android.Content.Context context = Platform.AppContext;
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && context.PackageManager?.CanRequestPackageInstalls() != true)
            {
                using global::Android.Content.Intent intent = new(
                    global::Android.Provider.Settings.ActionManageUnknownAppSources,
                    global::Android.Net.Uri.Parse($"package:{context.PackageName}"));
                intent.AddFlags(global::Android.Content.ActivityFlags.NewTask);
                context.StartActivity(intent);
                return false;
            }

            return true;
        });
#else
        return await Task.FromResult(OperatingSystem.IsWindows());
#endif
    }

    public async Task InstallAsync(string installerPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
#if WINDOWS
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            using Process installer = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = "/SILENT /CLOSEAPPLICATIONS",
                UseShellExecute = true
            }) ?? throw new InvalidOperationException("Unable to start the update installer.");
            Application.Current?.Quit();
        });
#elif ANDROID
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            global::Android.Content.Context context = Platform.AppContext;
            using Java.IO.File apk = new(installerPath);
            global::Android.Net.Uri uri = AndroidX.Core.Content.FileProvider.GetUriForFile(
                context, $"{context.PackageName}.fileProvider", apk)
                ?? throw new InvalidOperationException("Unable to share the update APK.");
            using global::Android.Content.Intent intent = new(global::Android.Content.Intent.ActionView);
            intent.SetDataAndType(uri, APK_CONTENT_TYPE);
            intent.AddFlags(global::Android.Content.ActivityFlags.GrantReadUriPermission |
                            global::Android.Content.ActivityFlags.NewTask);
            context.StartActivity(intent);
        });
#else
        await Task.CompletedTask;
        throw new PlatformNotSupportedException("In-app installation is only available on Windows and Android.");
#endif
    }
}
