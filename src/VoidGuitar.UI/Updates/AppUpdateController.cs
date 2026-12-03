using Microsoft.Extensions.Logging;
using VoidGuitar.Core.Interfaces;
using VoidGuitar.Core.Updates;

namespace VoidGuitar.UI.Updates;

public sealed class AppUpdateController(
    GitHubReleaseClient client, AppUpdateOptions options, IAppUpdateInstaller installer,
    ILogger<AppUpdateController> logger) : IDisposable
{
    private readonly GitHubReleaseClient _client = client;
    private readonly AppUpdateOptions _options = options;
    private readonly IAppUpdateInstaller _installer = installer;
    private readonly ILogger<AppUpdateController> _logger = logger;
    private readonly CancellationTokenSource _lifetime = new();

    public event Func<Task>? Changed;

    public string CurrentVersion => _options.CurrentVersion;
    public bool IsSupported => _options.IsConfigured;
    public bool IsBusy { get; private set; }
    public bool HasChecked { get; private set; }
    public AvailableAppUpdate? AvailableUpdate { get; private set; }
    public string Status { get; private set; } = "Проверка обновлений ещё не выполнялась.";
    public bool HasError { get; private set; }

    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (IsBusy || !IsSupported)
        {
            return;
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        IsBusy = true;
        HasError = false;
        Status = "Проверка обновлений…";
        await NotifyChangedAsync();
        try
        {
            AvailableUpdate = await _client.CheckAsync(linked.Token);
            Status = AvailableUpdate is null ? "Установлена последняя доступная версия." : $"Доступна версия {AvailableUpdate.Tag}.";
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            throw;
        }
        // Update failures must not interrupt practice at this UI boundary.
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to check for application updates");
            HasError = true;
            Status = "Не удалось проверить обновления. Проверьте подключение и повторите попытку.";
        }
        finally
        {
            HasChecked = true;
            IsBusy = false;
            await NotifyChangedAsync();
        }
    }

    public async Task InstallAsync(CancellationToken cancellationToken)
    {
        AvailableAppUpdate? update = AvailableUpdate;
        if (IsBusy || update is null)
        {
            return;
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        IsBusy = true;
        HasError = false;
        await NotifyChangedAsync();
        try
        {
            if (!await _installer.EnsureCanInstallAsync(linked.Token))
            {
                Status = "Разрешите установку из этого источника в настройках Android и нажмите «Обновить» ещё раз.";
                return;
            }

            string path = Path.Combine(_installer.DownloadDirectory, update.AssetName);
            await _client.DownloadAsync(update, path, ReportProgressAsync, linked.Token);
            Status = "Запуск установщика…";
            await NotifyChangedAsync();
            await _installer.InstallAsync(path, linked.Token);
            Status = "Завершите обновление в открывшемся установщике.";
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            throw;
        }
        // Installer and network failures are presented here without closing the app.
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to install application update {Tag}", update.Tag);
            HasError = true;
            Status = "Не удалось установить обновление. Повторите попытку.";
        }
        finally
        {
            IsBusy = false;
            await NotifyChangedAsync();
        }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private async Task ReportProgressAsync(int percent)
    {
        Status = $"Загрузка обновления: {percent}%.";
        await NotifyChangedAsync();
    }

    private async Task NotifyChangedAsync()
    {
        if (Changed is null)
        {
            return;
        }

        foreach (Func<Task> handler in Changed.GetInvocationList().Cast<Func<Task>>())
        {
            await handler();
        }
    }
}
