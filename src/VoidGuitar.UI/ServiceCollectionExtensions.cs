using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VoidGuitar.Core.Interfaces;
using VoidGuitar.Core.Updates;
using VoidGuitar.Core.Tablature;
using VoidGuitar.UI.Updates;
using VoidGuitar.Core.Training;
using VoidGuitar.UI.Audio;
using VoidGuitar.UI.Interop;
using VoidGuitar.UI.State;
using VoidGuitar.UI.Tablature;

namespace VoidGuitar.UI;

/// <summary>
/// Dependency injection registration helpers for VoidGuitar.UI shell, tablature, training, data access, and audio-UI bridge services.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddVoidGuitarUi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(new AppUpdateOptions(string.Empty, "1.0.0", string.Empty));
        services.TryAddSingleton<IAppUpdateInstaller, UnavailableAppUpdateInstaller>();
        services.AddHttpClient<GitHubReleaseClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddScoped<AppUpdateController>();

        services.AddScoped<ThemeState>();
        services.AddScoped<ShellOverlayState>();
        services.AddScoped<ThemeJsInterop>();
        services.AddSingleton<ITablatureParserService, AlphaTabParserService>();
        services.TryAddSingleton(new LocalTablatureStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoidGuitar")));
        services.TryAddSingleton(new SongsterrEndpoints());
        services.AddSingleton(provider => new SongsterrApiClient(endpoints: provider.GetRequiredService<SongsterrEndpoints>()));
        services.AddSingleton<SongsterrToAlphaTabScoreMapper>();
        services.AddSingleton<ISongsterrImportService, SongsterrImportService>();
        services.AddSingleton<AudioInputCoordinator>();
        services.AddScoped<MetronomeUiController>();
        services.AddScoped(provider => provider.GetRequiredService<MetronomeUiController>().Coordinator);
        services.AddScoped<TunerUiController>();
        services.AddScoped<AudioDiagnosticsController>();
        services.AddScoped<TrainingAudioSessionBridge>();
        services.AddScoped<UiDataAccessService>();

        services.AddSingleton<SongSkillAnalyzer>();
        services.AddSingleton<DailyWorkoutGenerator>();
        services.AddSingleton<DailyWorkoutSummaryBuilder>();
        services.AddSingleton<AnalyticsService>();

        return services;
    }
}
