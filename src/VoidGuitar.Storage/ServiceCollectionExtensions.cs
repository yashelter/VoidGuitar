using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Storage.Backup;
using VoidGuitar.Storage.Repositories;
using VoidGuitar.Storage.Sync;

namespace VoidGuitar.Storage;

/// <summary>
/// Dependency injection registration extensions for VoidGuitar.Storage.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddVoidGuitarStorage(
        this IServiceCollection services,
        string databasePath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var connectionString = BuildConnectionString(databasePath);

        return services.AddVoidGuitarStorage(options =>
            options.UseSqlite(connectionString));
    }

    public static IServiceCollection AddVoidGuitarStorage(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder> configureDbContext)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureDbContext);

        services.AddDbContext<VoidGuitarDbContext>(configureDbContext);
        services.AddScoped<DatabaseInitializer>();

        services.AddScoped<IChordCatalogRepository, ChordCatalogRepository>();
        services.AddScoped<ITheoryRepository, TheoryRepository>();
        services.AddScoped<IExerciseRepository, ExerciseRepository>();
        services.AddScoped<ISongRepository, SongRepository>();
        services.AddScoped<ISettingsRepository, SettingsRepository>();
        services.AddScoped<IPracticeRepository, PracticeRepository>();
        services.AddScoped<IDataExportImportService, DataExportImportService>();
        services.AddScoped<ISyncAgentService, SyncAgentService>();

        return services;
    }

    public static IServiceCollection AddVoidGuitarSyncClient(
        this IServiceCollection services,
        Uri serverBaseAddress)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serverBaseAddress);

        services.AddScoped(_ => new HttpClient { BaseAddress = serverBaseAddress });
        services.AddScoped<ISyncClient, HttpSyncClient>();
        return services;
    }

    private static string BuildConnectionString(string databasePath)
    {
        var trimmed = databasePath.Trim();
        if (trimmed.Contains("Data Source=", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (!string.Equals(trimmed, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(trimmed));
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        return new SqliteConnectionStringBuilder
        {
            DataSource = trimmed,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }
}
