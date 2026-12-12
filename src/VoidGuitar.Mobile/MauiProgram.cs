using Microsoft.Extensions.Logging;
using System.Reflection;
using System.Runtime.InteropServices;
using VoidGuitar.Core.Interfaces;
using VoidGuitar.Core.Updates;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.Mobile.Services;
using VoidGuitar.Storage;
using VoidGuitar.UI;

namespace VoidGuitar.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        MauiAppBuilder builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        builder.Services.AddMauiBlazorWebView();
        Assembly assembly = typeof(MauiProgram).Assembly;
        string repository = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "GitHubRepository")?.Value ?? string.Empty;
        string assetSuffix = OperatingSystem.IsAndroid()
            ? GitHubReleaseClient.ANDROID_ASSET_SUFFIX
            : OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? GitHubReleaseClient.WINDOWS_ASSET_SUFFIX
                : string.Empty;
        Version appVersion = assembly.GetName().Version!;
        string currentVersion = $"{appVersion.Major}.{appVersion.Minor}.{Math.Max(0, appVersion.Build)}";
        builder.Services.AddSingleton(new AppUpdateOptions(repository, currentVersion, assetSuffix));
        builder.Services.AddSingleton<IAppUpdateInstaller, MauiAppUpdateInstaller>();
        builder.Services.AddVoidGuitarUi();
        builder.Services.AddVoidGuitarStorage(Path.Combine(FileSystem.AppDataDirectory, "voidguitar.db"));
        builder.Services.AddSingleton<VoidGuitar.UI.Interfaces.ISyncCredentials, SyncCredentials>();

        RegisterAudioServices(builder.Services);

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    private static void RegisterAudioServices(IServiceCollection services)
    {
        services.AddSingleton(_ => new SimulatedAudioInputService(new SimulatedAudioInputOptions
        {
            DefaultSampleRate = 48000,
            FrameSize = 1024,
            RealTimePacing = true,
            IdleNoiseAmplitude = 0.0002f
        }));

#if ANDROID
        services.AddSingleton<Platforms.Android.AndroidAudioInputService>();
        services.AddSingleton<HybridAudioInputService>(sp => new HybridAudioInputService(
            sp.GetRequiredService<Platforms.Android.AndroidAudioInputService>(),
            sp.GetRequiredService<SimulatedAudioInputService>()));
        services.AddSingleton<IAudioOutputService, Platforms.Android.AndroidAudioOutputService>();
        services.AddSingleton<IAsioControlService, UnsupportedAsioControlService>();
#elif IOS || MACCATALYST
        services.AddSingleton<Platforms.iOS.IosAudioInputService>();
        services.AddSingleton<HybridAudioInputService>(sp => new HybridAudioInputService(
            sp.GetRequiredService<Platforms.iOS.IosAudioInputService>(),
            sp.GetRequiredService<SimulatedAudioInputService>()));
        services.AddSingleton<IAudioOutputService, Platforms.iOS.IosAudioOutputService>();
        services.AddSingleton<IAsioControlService, UnsupportedAsioControlService>();
#elif WINDOWS
        services.AddSingleton<Platforms.Windows.AsioStaDispatcher>();
        services.AddSingleton<Platforms.Windows.WindowsAudioInputService>();
        services.AddSingleton<HybridAudioInputService>(sp => new HybridAudioInputService(
            sp.GetRequiredService<Platforms.Windows.WindowsAudioInputService>(),
            sp.GetRequiredService<SimulatedAudioInputService>()));
        services.AddSingleton<IAudioOutputService, Platforms.Windows.WindowsAudioOutputService>();
        services.AddSingleton<IAsioControlService, Platforms.Windows.WindowsAsioControlService>();
#else
        services.AddSingleton<HybridAudioInputService>(sp =>
        {
            var simulated = sp.GetRequiredService<SimulatedAudioInputService>();
            return new HybridAudioInputService(simulated, simulated);
        });
        services.AddSingleton<IAudioOutputService, FallbackAudioOutputService>();
        services.AddSingleton<IAsioControlService, UnsupportedAsioControlService>();
#endif

        services.AddSingleton<IAudioInputService>(sp => sp.GetRequiredService<HybridAudioInputService>());
    }
}
