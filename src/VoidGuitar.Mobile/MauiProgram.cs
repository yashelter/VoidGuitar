using Microsoft.Extensions.Logging;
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
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddVoidGuitarUi();
        builder.Services.AddVoidGuitarStorage(Path.Combine(FileSystem.AppDataDirectory, "voidguitar.db"));
        builder.Services.AddVoidGuitarSyncClient(new Uri("http://localhost:5000"));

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
#elif IOS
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
