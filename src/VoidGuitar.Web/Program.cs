using Microsoft.AspNetCore.DataProtection;
using Microsoft.Net.Http.Headers;
using VoidGuitar.Storage;
using VoidGuitar.UI;
using VoidGuitar.UI.Tablature;
#if VG_WINDOWS_TRAY
using VoidGuitar.Web.Desktop;
#endif

namespace VoidGuitar.Web;

public static class Program
{
    private const int PORT = 5188;

    [STAThread]
    public static int Main(string[] args)
    {
        bool headless = args.Any(a =>
            string.Equals(a, "--headless", StringComparison.OrdinalIgnoreCase)
            || string.Equals(a, "--no-tray", StringComparison.OrdinalIgnoreCase));
        bool silentAutostart = args.Any(a =>
            string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));

        string[] webArgs = args
            .Where(a => !string.Equals(a, "--headless", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(a, "--no-tray", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        (int port, string dataDirectory) = ResolveBootstrapSettings(webArgs);
        string url = $"http://localhost:{port}";

#if VG_WINDOWS_TRAY
        if (!headless)
        {
            TrayHost.Run(
                async ct =>
                {
                    WebApplication app = await BuildWebAppAsync(webArgs, port, dataDirectory, ct);
                    await app.StartAsync(ct);
                    return app;
                },
                url,
                dataDirectory,
                silentAutostart);
            return 0;
        }
#endif

        WebApplication headlessApp = BuildWebAppAsync(webArgs, port, dataDirectory, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        headlessApp.RunAsync().GetAwaiter().GetResult();
        return 0;
    }

    private static (int Port, string DataDirectory) ResolveBootstrapSettings(string[] args)
    {
        IConfigurationRoot config = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .AddCommandLine(args)
            .Build();

        int port = config.GetValue("VoidGuitar:Port", PORT);
        string dataDirectory = config["VoidGuitar:DataDirectory"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoidGuitar");
        return (port, dataDirectory);
    }

    private static async Task<WebApplication> BuildWebAppAsync(
        string[] args,
        int port,
        string dataDirectory,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(dataDirectory);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.WebHost.UseStaticWebAssets();
        builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(port));
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
        builder.Services.AddSingleton(new LocalTablatureStore(dataDirectory));

        string bundledSoundfontsDir = Path.Combine(AppContext.BaseDirectory, "soundfonts");
        string[] searchDirs = [dataDirectory, bundledSoundfontsDir];

        (string? bankName, string? bankPath) = FindSoundFont(
            searchDirs,
            ["electric-live.sf2", "electric-di.sf2", "electric-pick.sf2", "electric.sf2"]);
        (string? generalBankName, string? generalBankPath) = FindSoundFont(
            searchDirs,
            ["general.sf2", "MuseScore_General.sf2", "GeneralUser_GS.sf2"]);
        (string? guitarsBankName, string? guitarsBankPath) = FindSoundFont(
            searchDirs,
            ["guitars.sf2", "Guitars-Universal-V1.5.sf2"]);

        ElectricBank bank = new(bankName ?? string.Empty, generalBankName ?? string.Empty, guitarsBankName ?? string.Empty);
        builder.Services.AddSingleton(bank);
        builder.Services.AddVoidGuitarUi();
        builder.Services.AddVoidGuitarStorage(Path.Combine(dataDirectory, "voidguitar-web.db"));

        WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            DatabaseInitializer initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
            await initializer.EnsureInitializedAsync(cancellationToken);
        }

        // AlphaTab lazily populates a shared glyph list without synchronization.
        _ = new AlphaTab.Settings();
        app.UseAntiforgery();
        app.MapStaticAssets();

        MapSoundFontEndpoint(app, bank.Url, bankPath);
        MapSoundFontEndpoint(app, bank.GeneralUrl, generalBankPath);
        MapSoundFontEndpoint(app, bank.GuitarsUrl, guitarsBankPath);

        app.MapGet("/", () => Results.Redirect("/songs"));
        app.MapRazorComponents<Components.App>().AddInteractiveServerRenderMode();
        return app;
    }

    private static (string? FileName, string? FullPath) FindSoundFont(
        string[] searchDirectories,
        string[] candidateFileNames)
    {
        foreach (string dir in searchDirectories)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                continue;
            }

            foreach (string name in candidateFileNames)
            {
                string fullPath = Path.Combine(dir, name);
                if (File.Exists(fullPath))
                {
                    return (name, fullPath);
                }
            }
        }

        return (null, null);
    }

    private static void MapSoundFontEndpoint(WebApplication app, string url, string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
        {
            return;
        }

        FileInfo info = new(fullPath);
        DateTimeOffset lastModified = new(info.LastWriteTimeUtc, TimeSpan.Zero);
        EntityTagHeaderValue etag = new($"\"{info.Length:X}-{info.LastWriteTimeUtc.Ticks:X}\"");

        app.MapGet(url, (HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "public, max-age=31536000";
            return Results.File(
                fullPath,
                contentType: "application/octet-stream",
                lastModified: lastModified,
                entityTag: etag,
                enableRangeProcessing: true);
        });
    }
}
