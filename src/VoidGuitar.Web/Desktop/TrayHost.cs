#if WINDOWS
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using VoidGuitar.Core.Updates;

namespace VoidGuitar.Web.Desktop;

internal static class TrayHost
{
    internal const string SINGLE_INSTANCE_MUTEX_NAME = @"Local\VoidGuitar.Desktop.SingleInstance";

    public static void Run(
        Func<CancellationToken, Task<WebApplication>> buildAndStartServer,
        string url,
        string dataDirectory,
        bool silentAutostart)
    {
        using Mutex instanceMutex = new(initiallyOwned: true, SINGLE_INSTANCE_MUTEX_NAME, out bool createdNew);
        if (!createdNew)
        {
            if (!silentAutostart)
            {
                OpenUrl(url);
            }

            return;
        }

        ApplicationConfiguration.Initialize();

        using var cts = new CancellationTokenSource();
        WebApplication? serverApp = null;
        try
        {
            serverApp = buildAndStartServer(cts.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось запустить локальный сервер VoidGuitar ({url}):\n\n{ex.Message}",
                "VoidGuitar",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        if (!silentAutostart)
        {
            OpenUrl(url);
        }

        using var context = new VoidGuitarTrayContext(serverApp, url, dataDirectory);
        Application.Run(context);
    }

    internal static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore browser launch errors if default browser handler is missing.
        }
    }

    private sealed class VoidGuitarTrayContext : ApplicationContext
    {
        private readonly WebApplication _serverApp;
        private readonly string _url;
        private readonly string _dataDirectory;
        private readonly DesktopAppUpdater _updater;
        private readonly SynchronizationContext _uiContext;
        private readonly CancellationTokenSource _lifetimeCts = new();
        private readonly System.Windows.Forms.Timer _periodicUpdateTimer;
        private readonly NotifyIcon _notifyIcon;
        private readonly Icon _trayIcon;
        private readonly ToolStripMenuItem _autostartItem;
        private readonly ToolStripMenuItem _updateItem;
        private readonly Font _regularFont;
        private readonly Font _boldFont;
        private AvailableAppUpdate? _pendingUpdate;
        private bool _isCheckingOrUpdating;
        private bool _exiting;

        public VoidGuitarTrayContext(WebApplication serverApp, string url, string dataDirectory)
        {
            _serverApp = serverApp;
            _url = url;
            _dataDirectory = dataDirectory;
            _updater = new DesktopAppUpdater(dataDirectory);
            _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            _trayIcon = LoadAppIcon();

            var menu = new ContextMenuStrip();
            _regularFont = menu.Font;
            _boldFont = new Font(menu.Font, FontStyle.Bold);

            var openItem = new ToolStripMenuItem("Открыть VoidGuitar")
            {
                Font = _boldFont
            };
            openItem.Click += (_, _) => OpenUrl(_url);
            menu.Items.Add(openItem);

            var copyUrlItem = new ToolStripMenuItem($"Скопировать адрес ({_url})");
            copyUrlItem.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(_url);
                }
                catch
                {
                }
            };
            menu.Items.Add(copyUrlItem);

            menu.Items.Add(new ToolStripSeparator());

            _updateItem = new ToolStripMenuItem($"Проверить обновления (v{_updater.CurrentVersion})");
            _updateItem.Click += (_, _) => OnUpdateMenuClicked();
            menu.Items.Add(_updateItem);

            _autostartItem = new ToolStripMenuItem("Запускать вместе с Windows")
            {
                CheckOnClick = true,
                Checked = WindowsAutostart.IsEnabled()
            };
            _autostartItem.Click += (_, _) =>
            {
                try
                {
                    WindowsAutostart.SetEnabled(_autostartItem.Checked);
                }
                catch (Exception ex)
                {
                    _autostartItem.Checked = WindowsAutostart.IsEnabled();
                    MessageBox.Show(
                        $"Не удалось изменить настройку автозапуска:\n{ex.Message}",
                        "VoidGuitar",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            };
            menu.Items.Add(_autostartItem);

            var dataDirItem = new ToolStripMenuItem("Открыть папку данных");
            dataDirItem.Click += (_, _) => OpenDataDirectory();
            menu.Items.Add(dataDirItem);

            menu.Items.Add(new ToolStripSeparator());

            var exitItem = new ToolStripMenuItem("Выход");
            exitItem.Click += (_, _) => ExitApplication();
            menu.Items.Add(exitItem);

            _notifyIcon = new NotifyIcon
            {
                Icon = _trayIcon,
                Text = $"VoidGuitar v{_updater.CurrentVersion}",
                ContextMenuStrip = menu,
                Visible = true
            };
            _notifyIcon.DoubleClick += (_, _) => OpenUrl(_url);
            _notifyIcon.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    OpenUrl(_url);
                }
            };
            _notifyIcon.BalloonTipClicked += (_, _) =>
            {
                if (_pendingUpdate is not null && !_isCheckingOrUpdating)
                {
                    _ = DownloadAndInstallUpdateAsync(_pendingUpdate);
                }
            };

            // Automatic background update check shortly after launch and every 6 hours.
            _ = RunDelayedInitialUpdateCheckAsync();
            _periodicUpdateTimer = new System.Windows.Forms.Timer
            {
                Interval = (int)TimeSpan.FromHours(6).TotalMilliseconds
            };
            _periodicUpdateTimer.Tick += (_, _) => _ = CheckForUpdatesAsync(interactive: false);
            _periodicUpdateTimer.Start();
        }

        private async Task RunDelayedInitialUpdateCheckAsync()
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(8), _lifetimeCts.Token);
                await CheckForUpdatesAsync(interactive: false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void OnUpdateMenuClicked()
        {
            if (_isCheckingOrUpdating)
            {
                return;
            }

            if (_pendingUpdate is not null)
            {
                _ = DownloadAndInstallUpdateAsync(_pendingUpdate);
            }
            else
            {
                _ = CheckForUpdatesAsync(interactive: true);
            }
        }

        private async Task CheckForUpdatesAsync(bool interactive)
        {
            if (_isCheckingOrUpdating || _exiting)
            {
                return;
            }

            _isCheckingOrUpdating = true;
            PostToUi(() =>
            {
                _updateItem.Enabled = false;
                _updateItem.Text = "Проверка обновлений...";
            });

            try
            {
                AvailableAppUpdate? update = await _updater.CheckForUpdateAsync(_lifetimeCts.Token);
                if (update is not null)
                {
                    bool isNewlyDiscovered = _pendingUpdate?.Tag != update.Tag;
                    _pendingUpdate = update;
                    PostToUi(() =>
                    {
                        _updateItem.Font = _boldFont;
                        _updateItem.Text = $"Обновить до {update.Tag}";
                        _updateItem.Enabled = true;

                        if (interactive)
                        {
                            DialogResult choice = MessageBox.Show(
                                $"Доступна новая версия VoidGuitar {update.Tag} (текущая v{_updater.CurrentVersion}).\n\nСкачать и установить обновление сейчас?",
                                "Обновление VoidGuitar",
                                MessageBoxButtons.YesNo,
                                MessageBoxIcon.Information);
                            if (choice == DialogResult.Yes)
                            {
                                _ = DownloadAndInstallUpdateAsync(update);
                            }
                        }
                        else if (isNewlyDiscovered)
                        {
                            _notifyIcon.ShowBalloonTip(
                                7000,
                                $"Доступно обновление VoidGuitar {update.Tag}",
                                "Нажмите на уведомление или выберите «Обновить» в меню трея.",
                                ToolTipIcon.Info);
                        }
                    });
                }
                else
                {
                    _pendingUpdate = null;
                    PostToUi(() =>
                    {
                        _updateItem.Font = _regularFont;
                        _updateItem.Text = $"Проверить обновления (v{_updater.CurrentVersion})";
                        _updateItem.Enabled = true;
                        if (interactive)
                        {
                            MessageBox.Show(
                                $"У вас установлена актуальная версия VoidGuitar v{_updater.CurrentVersion}.",
                                "Обновление VoidGuitar",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                PostToUi(() =>
                {
                    _updateItem.Font = _regularFont;
                    _updateItem.Text = $"Проверить обновления (v{_updater.CurrentVersion})";
                    _updateItem.Enabled = true;
                    if (interactive)
                    {
                        MessageBox.Show(
                            $"Не удалось проверить обновления на GitHub:\n{ex.Message}",
                            "Обновление VoidGuitar",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }
                });
            }
            finally
            {
                _isCheckingOrUpdating = false;
            }
        }

        private async Task DownloadAndInstallUpdateAsync(AvailableAppUpdate update)
        {
            if (_isCheckingOrUpdating || _exiting)
            {
                return;
            }

            _isCheckingOrUpdating = true;
            PostToUi(() =>
            {
                _updateItem.Enabled = false;
                _updateItem.Text = $"Скачивание {update.Tag} (0%)...";
            });

            try
            {
                string installerPath = await _updater.DownloadInstallerAsync(
                    update,
                    percent =>
                    {
                        PostToUi(() => _updateItem.Text = $"Скачивание {update.Tag} ({percent}%)...");
                        return Task.CompletedTask;
                    },
                    _lifetimeCts.Token);

                PostToUi(() =>
                {
                    try
                    {
                        DesktopAppUpdater.LaunchInstaller(installerPath);
                        ExitApplication();
                    }
                    catch (Exception launchEx)
                    {
                        _updateItem.Enabled = true;
                        _updateItem.Text = $"Обновить до {update.Tag}";
                        MessageBox.Show(
                            $"Не удалось запустить установщик обновления:\n{launchEx.Message}",
                            "Обновление VoidGuitar",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                });
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                PostToUi(() =>
                {
                    _updateItem.Enabled = true;
                    _updateItem.Text = $"Обновить до {update.Tag}";
                    MessageBox.Show(
                        $"Ошибка загрузки обновления {update.Tag}:\n{ex.Message}",
                        "Обновление VoidGuitar",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                });
            }
            finally
            {
                _isCheckingOrUpdating = false;
            }
        }

        private void PostToUi(Action action)
        {
            if (_exiting)
            {
                return;
            }

            _uiContext.Post(_ =>
            {
                if (!_exiting)
                {
                    action();
                }
            }, null);
        }

        private void OpenDataDirectory()
        {
            try
            {
                Directory.CreateDirectory(_dataDirectory);
                Process.Start(new ProcessStartInfo("explorer.exe", _dataDirectory) { UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void ExitApplication()
        {
            if (_exiting)
            {
                return;
            }

            _exiting = true;
            _periodicUpdateTimer.Stop();
            _lifetimeCts.Cancel();
            _notifyIcon.Visible = false;
            try
            {
                using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                _serverApp.StopAsync(stopCts.Token).GetAwaiter().GetResult();
                _serverApp.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch
            {
            }

            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _periodicUpdateTimer.Dispose();
                _lifetimeCts.Dispose();
                _updater.Dispose();
                _boldFont.Dispose();
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _trayIcon.Dispose();
            }

            base.Dispose(disposing);
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                Assembly assembly = typeof(TrayHost).Assembly;
                string? resourceName = assembly.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("voidguitar.ico", StringComparison.OrdinalIgnoreCase));
                if (resourceName is not null)
                {
                    using Stream? stream = assembly.GetManifestResourceStream(resourceName);
                    if (stream is not null)
                    {
                        return new Icon(stream);
                    }
                }

                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    Icon? extracted = Icon.ExtractAssociatedIcon(exePath);
                    if (extracted is not null)
                    {
                        return extracted;
                    }
                }
            }
            catch
            {
            }

            return SystemIcons.Application;
        }
    }
}
#endif
