using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Core.Tablature;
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

        services.AddScoped<ThemeState>();
        services.AddScoped<ShellOverlayState>();
        services.AddScoped<ThemeJsInterop>();
        services.AddSingleton<ITablatureParserService, AlphaTabParserService>();
        services.AddSingleton(_ => new SongsterrApiClient());
        services.AddSingleton<SongsterrToAlphaTabScoreMapper>();
        services.AddSingleton<ISongsterrImportService, SongsterrImportService>();
        services.AddScoped<MetronomeUiController>();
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
