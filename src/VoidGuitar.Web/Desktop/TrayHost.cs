#if VG_WINDOWS_TRAY
using System.Diagnostics;
using System.Runtime.InteropServices;
using VoidGuitar.Core.Updates;

namespace VoidGuitar.Web.Desktop;

internal static class TrayHost
{
    internal const string SINGLE_INSTANCE_MUTEX_NAME = @"Local\VoidGuitar.Desktop.SingleInstance";

    private const uint WM_DESTROY = 0x0002;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_USER = 0x0400;
    private const uint WM_TRAYICON = WM_USER + 1;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint NIN_BALLOONUSERCLICK = WM_USER + 5;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;
    private const uint NIIF_INFO = 0x00000001;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_GRAYED = 0x00000001;
    private const uint MF_CHECKED = 0x00000008;
    private const uint MF_SEPARATOR = 0x00000800;

    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_NONOTIFY = 0x0080;
    private const uint TPM_RETURNCMD = 0x0100;

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const uint LR_DEFAULTSIZE = 0x00000040;
    private static readonly nint IDI_APPLICATION = 32512;

    private const uint MB_OK = 0x00000000;
    private const uint MB_YESNO = 0x00000004;
    private const uint MB_ICONERROR = 0x00000010;
    private const uint MB_ICONWARNING = 0x00000030;
    private const uint MB_ICONINFORMATION = 0x00000040;
    private const int IDYES = 6;

    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

    private const uint CMD_OPEN = 1001;
    private const uint CMD_COPY_URL = 1002;
    private const uint CMD_UPDATE = 1003;
    private const uint CMD_AUTOSTART = 1004;
    private const uint CMD_DATA_DIR = 1005;
    private const uint CMD_EXIT = 1006;

    private const nuint TIMER_PERIODIC_UPDATE = 1;

    private delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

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

        using var startCts = new CancellationTokenSource();
        WebApplication? serverApp;
        try
        {
            serverApp = buildAndStartServer(startCts.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            ShowMessage(
                $"Не удалось запустить локальный сервер VoidGuitar ({url}):\n\n{ex.Message}",
                "VoidGuitar",
                MB_OK | MB_ICONERROR);
            return;
        }

        if (!silentAutostart)
        {
            OpenUrl(url);
        }

        using var runner = new NativeTrayRunner(serverApp, url, dataDirectory);
        runner.RunMessageLoop();
    }

    internal static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private sealed class NativeTrayRunner : IDisposable
    {
        private readonly WebApplication _serverApp;
        private readonly string _url;
        private readonly string _dataDirectory;
        private readonly DesktopAppUpdater _updater;
        private readonly CancellationTokenSource _lifetimeCts = new();
        private readonly WndProcDelegate _wndProc;
        private readonly nint _hIcon;
        private readonly bool _ownsIcon;
        private nint _hWnd;
        private AvailableAppUpdate? _pendingUpdate;
        private string _updateStatusLabel;
        private volatile bool _isBusy;
        private volatile bool _exiting;

        public NativeTrayRunner(WebApplication serverApp, string url, string dataDirectory)
        {
            _serverApp = serverApp;
            _url = url;
            _dataDirectory = dataDirectory;
            _updater = new DesktopAppUpdater(dataDirectory);
            _updateStatusLabel = $"Проверить обновления (v{_updater.CurrentVersion})";
            _wndProc = WndProc;
            (_hIcon, _ownsIcon) = LoadTrayIcon();
        }

        public void RunMessageLoop()
        {
            const string className = "VoidGuitarTrayWindowClass";
            nint hInstance = GetModuleHandleW(null);

            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = hInstance,
                lpszClassName = className
            };
            RegisterClassExW(ref wc);

            _hWnd = CreateWindowExW(0, className, "VoidGuitar", 0, 0, 0, 0, 0, 0, 0, hInstance, 0);
            if (_hWnd == 0)
            {
                ShutdownServer();
                return;
            }

            AddOrModifyTrayIcon(NIM_ADD, $"VoidGuitar v{_updater.CurrentVersion}", null, null);
            SetTimer(_hWnd, TIMER_PERIODIC_UPDATE, (uint)TimeSpan.FromHours(6).TotalMilliseconds, 0);

            _ = RunDelayedInitialUpdateCheckAsync();

            while (GetMessageW(out MSG msg, 0, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }

            KillTimer(_hWnd, TIMER_PERIODIC_UPDATE);
            RemoveTrayIcon();
            ShutdownServer();
        }

        private nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
        {
            if (msg == WM_TRAYICON)
            {
                uint eventCode = (uint)(lParam.ToInt64() & 0xFFFF);
                if (eventCode is WM_LBUTTONUP or WM_LBUTTONDBLCLK)
                {
                    OpenUrl(_url);
                    return 0;
                }

                if (eventCode == WM_RBUTTONUP)
                {
                    ShowContextMenu();
                    return 0;
                }

                if (eventCode == NIN_BALLOONUSERCLICK && _pendingUpdate is not null && !_isBusy)
                {
                    _ = DownloadAndInstallAsync(_pendingUpdate);
                    return 0;
                }
            }
            else if (msg == WM_TIMER && (nuint)wParam == TIMER_PERIODIC_UPDATE)
            {
                _ = CheckForUpdatesAsync(interactive: false);
                return 0;
            }
            else if (msg == WM_DESTROY)
            {
                PostQuitMessage(0);
                return 0;
            }

            return DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        private void ShowContextMenu()
        {
            nint menu = CreatePopupMenu();
            if (menu == 0)
            {
                return;
            }

            try
            {
                AppendMenuW(menu, MF_STRING, CMD_OPEN, "Открыть VoidGuitar");
                AppendMenuW(menu, MF_STRING, CMD_COPY_URL, $"Скопировать адрес ({_url})");
                AppendMenuW(menu, MF_SEPARATOR, 0, null);

                uint updateFlags = MF_STRING | (_isBusy ? MF_GRAYED : 0u);
                AppendMenuW(menu, updateFlags, CMD_UPDATE, _updateStatusLabel);

                uint autoFlags = MF_STRING | (WindowsAutostart.IsEnabled() ? MF_CHECKED : 0u);
                AppendMenuW(menu, autoFlags, CMD_AUTOSTART, "Запускать вместе с Windows");
                AppendMenuW(menu, MF_STRING, CMD_DATA_DIR, "Открыть папку данных");
                AppendMenuW(menu, MF_SEPARATOR, 0, null);
                AppendMenuW(menu, MF_STRING, CMD_EXIT, "Выход");

                SetForegroundWindow(_hWnd);
                GetCursorPos(out POINT pt);
                uint cmd = TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_NONOTIFY | TPM_RETURNCMD, pt.X, pt.Y, 0, _hWnd, 0);
                PostMessageW(_hWnd, 0, 0, 0);

                HandleMenuCommand(cmd);
            }
            finally
            {
                DestroyMenu(menu);
            }
        }

        private void HandleMenuCommand(uint cmd)
        {
            switch (cmd)
            {
                case CMD_OPEN:
                    OpenUrl(_url);
                    break;
                case CMD_COPY_URL:
                    CopyToClipboard(_url);
                    break;
                case CMD_UPDATE:
                    if (!_isBusy)
                    {
                        if (_pendingUpdate is not null)
                        {
                            _ = DownloadAndInstallAsync(_pendingUpdate);
                        }
                        else
                        {
                            _ = CheckForUpdatesAsync(interactive: true);
                        }
                    }
                    break;
                case CMD_AUTOSTART:
                    try
                    {
                        WindowsAutostart.SetEnabled(!WindowsAutostart.IsEnabled());
                    }
                    catch (Exception ex)
                    {
                        ShowMessage($"Не удалось изменить автозапуск:\n{ex.Message}", "VoidGuitar", MB_OK | MB_ICONWARNING);
                    }
                    break;
                case CMD_DATA_DIR:
                    try
                    {
                        Directory.CreateDirectory(_dataDirectory);
                        Process.Start(new ProcessStartInfo("explorer.exe", _dataDirectory) { UseShellExecute = true });
                    }
                    catch
                    {
                    }
                    break;
                case CMD_EXIT:
                    RequestExit();
                    break;
            }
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

        private async Task CheckForUpdatesAsync(bool interactive)
        {
            if (_isBusy || _exiting)
            {
                return;
            }

            _isBusy = true;
            _updateStatusLabel = "Проверка обновлений...";
            try
            {
                AvailableAppUpdate? update = await _updater.CheckForUpdateAsync(_lifetimeCts.Token);
                if (update is not null)
                {
                    bool newlyFound = _pendingUpdate?.Tag != update.Tag;
                    _pendingUpdate = update;
                    _updateStatusLabel = $"Обновить до {update.Tag}";

                    if (interactive)
                    {
                        int choice = ShowMessage(
                            $"Доступна новая версия VoidGuitar {update.Tag} (текущая v{_updater.CurrentVersion}).\n\nСкачать и установить обновление сейчас?",
                            "Обновление VoidGuitar",
                            MB_YESNO | MB_ICONINFORMATION);
                        if (choice == IDYES)
                        {
                            _isBusy = false;
                            await DownloadAndInstallAsync(update);
                            return;
                        }
                    }
                    else if (newlyFound)
                    {
                        AddOrModifyTrayIcon(
                            NIM_MODIFY,
                            $"VoidGuitar v{_updater.CurrentVersion}",
                            $"Доступно обновление VoidGuitar {update.Tag}",
                            "Нажмите на уведомление или выберите «Обновить» в меню трея.");
                    }
                }
                else
                {
                    _pendingUpdate = null;
                    _updateStatusLabel = $"Проверить обновления (v{_updater.CurrentVersion})";
                    if (interactive)
                    {
                        ShowMessage(
                            $"У вас установлена актуальная версия VoidGuitar v{_updater.CurrentVersion}.",
                            "Обновление VoidGuitar",
                            MB_OK | MB_ICONINFORMATION);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _updateStatusLabel = $"Проверить обновления (v{_updater.CurrentVersion})";
                if (interactive)
                {
                    ShowMessage($"Не удалось проверить обновления на GitHub:\n{ex.Message}", "Обновление VoidGuitar", MB_OK | MB_ICONWARNING);
                }
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async Task DownloadAndInstallAsync(AvailableAppUpdate update)
        {
            if (_isBusy || _exiting)
            {
                return;
            }

            _isBusy = true;
            _updateStatusLabel = $"Скачивание {update.Tag} (0%)...";
            try
            {
                string installerPath = await _updater.DownloadInstallerAsync(
                    update,
                    percent =>
                    {
                        _updateStatusLabel = $"Скачивание {update.Tag} ({percent}%)...";
                        return Task.CompletedTask;
                    },
                    _lifetimeCts.Token);

                DesktopAppUpdater.LaunchInstaller(installerPath);
                RequestExit();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _updateStatusLabel = $"Обновить до {update.Tag}";
                ShowMessage($"Ошибка загрузки обновления {update.Tag}:\n{ex.Message}", "Обновление VoidGuitar", MB_OK | MB_ICONERROR);
            }
            finally
            {
                _isBusy = false;
            }
        }

        private void RequestExit()
        {
            if (_exiting)
            {
                return;
            }

            _exiting = true;
            _lifetimeCts.Cancel();
            if (_hWnd != 0)
            {
                PostMessageW(_hWnd, WM_DESTROY, 0, 0);
            }
        }

        private void ShutdownServer()
        {
            try
            {
                using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                _serverApp.StopAsync(stopCts.Token).GetAwaiter().GetResult();
                _serverApp.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch
            {
            }
        }

        private void AddOrModifyTrayIcon(uint message, string tip, string? balloonTitle, string? balloonText)
        {
            var data = new NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _hWnd,
                uID = 1,
                uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | (balloonTitle is not null ? NIF_INFO : 0u),
                uCallbackMessage = WM_TRAYICON,
                hIcon = _hIcon,
                szTip = tip,
                szInfoTitle = balloonTitle ?? string.Empty,
                szInfo = balloonText ?? string.Empty,
                dwInfoFlags = NIIF_INFO
            };
            Shell_NotifyIconW(message, ref data);
        }

        private void RemoveTrayIcon()
        {
            var data = new NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _hWnd,
                uID = 1
            };
            Shell_NotifyIconW(NIM_DELETE, ref data);
        }

        private static (nint Icon, bool OwnsIcon) LoadTrayIcon()
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Resources", "voidguitar.ico");
            if (File.Exists(iconPath))
            {
                nint loaded = LoadImageW(0, iconPath, IMAGE_ICON, 32, 32, LR_LOADFROMFILE | LR_DEFAULTSIZE);
                if (loaded != 0)
                {
                    return (loaded, true);
                }
            }

            return (LoadIconW(0, IDI_APPLICATION), false);
        }

        private static void CopyToClipboard(string text)
        {
            if (!OpenClipboard(0))
            {
                return;
            }

            try
            {
                EmptyClipboard();
                nint hGlobal = GlobalAlloc(GMEM_MOVEABLE, (nuint)((text.Length + 1) * 2));
                if (hGlobal == 0)
                {
                    return;
                }

                nint ptr = GlobalLock(hGlobal);
                if (ptr != 0)
                {
                    try
                    {
                        Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
                        Marshal.WriteInt16(ptr, text.Length * 2, 0);
                    }
                    finally
                    {
                        GlobalUnlock(hGlobal);
                    }

                    if (SetClipboardData(CF_UNICODETEXT, hGlobal) == 0)
                    {
                        GlobalFree(hGlobal);
                    }
                }
                else
                {
                    GlobalFree(hGlobal);
                }
            }
            finally
            {
                CloseClipboard();
            }
        }

        public void Dispose()
        {
            _lifetimeCts.Cancel();
            _lifetimeCts.Dispose();
            _updater.Dispose();
            if (_ownsIcon && _hIcon != 0)
            {
                DestroyIcon(_hIcon);
            }
        }
    }

    private static int ShowMessage(string text, string caption, uint type) =>
        MessageBoxW(0, text, caption, type);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hWnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public POINT pt;
        public uint lPrivate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? lpModuleName);

    [DllImport("kernel32.dll")]
    private static extern nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [DllImport("kernel32.dll")]
    private static extern nint GlobalLock(nint hMem);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(nint hMem);

    [DllImport("kernel32.dll")]
    private static extern nint GlobalFree(nint hMem);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nuint SetTimer(nint hWnd, nuint nIDEvent, uint uElapse, nint lpTimerFunc);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool KillTimer(nint hWnd, nuint uIDEvent);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(nint hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(nint hMenu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(nint hMenu, uint uFlags, int x, int y, int nReserved, nint hWnd, nint prcRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImageW(nint hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern nint LoadIconW(nint hInstance, nint lpIconName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(nint hWndNewOwner);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    private static extern nint SetClipboardData(uint uFormat, nint hMem);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);
}
#endif
