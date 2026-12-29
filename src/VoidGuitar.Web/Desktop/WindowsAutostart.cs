#if VG_WINDOWS_TRAY
using System.Runtime.InteropServices;
using System.Text;

namespace VoidGuitar.Web.Desktop;

internal static class WindowsAutostart
{
    private const string RUN_KEY_PATH = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string VALUE_NAME = "VoidGuitar";
    private static readonly nint HKEY_CURRENT_USER = unchecked((nint)0x80000001);
    private const uint KEY_READ = 0x20019;
    private const uint KEY_WRITE = 0x20006;
    private const uint REG_SZ = 1;

    public static bool IsEnabled()
    {
        if (RegOpenKeyExW(HKEY_CURRENT_USER, RUN_KEY_PATH, 0, KEY_READ, out nint key) != 0)
        {
            return false;
        }

        try
        {
            uint type = 0;
            uint size = 0;
            int status = RegQueryValueExW(key, VALUE_NAME, 0, ref type, 0, ref size);
            return status == 0 && size > 2;
        }
        finally
        {
            _ = RegCloseKey(key);
        }
    }

    public static void SetEnabled(bool enabled)
    {
        if (RegCreateKeyExW(HKEY_CURRENT_USER, RUN_KEY_PATH, 0, null, 0, KEY_WRITE, 0, out nint key, out _) != 0)
        {
            throw new InvalidOperationException("Не удалось открыть ветку реестра автозапуска.");
        }

        try
        {
            if (enabled)
            {
                string? processPath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(processPath))
                {
                    return;
                }

                string command = $"\"{processPath}\" --autostart\0";
                byte[] bytes = Encoding.Unicode.GetBytes(command);
                int status = RegSetValueExW(key, VALUE_NAME, 0, REG_SZ, bytes, (uint)bytes.Length);
                if (status != 0)
                {
                    throw new InvalidOperationException($"Ошибка записи автозапуска (код {status}).");
                }
            }
            else
            {
                _ = RegDeleteValueW(key, VALUE_NAME);
            }
        }
        finally
        {
            _ = RegCloseKey(key);
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyExW(nint hKey, string lpSubKey, uint ulOptions, uint samDesired, out nint phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegCreateKeyExW(
        nint hKey,
        string lpSubKey,
        uint reserved,
        string? lpClass,
        uint dwOptions,
        uint samDesired,
        nint lpSecurityAttributes,
        out nint phkResult,
        out uint lpdwDisposition);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegQueryValueExW(nint hKey, string lpValueName, nint lpReserved, ref uint lpType, nint lpData, ref uint lpcbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegSetValueExW(nint hKey, string lpValueName, uint reserved, uint dwType, byte[] lpData, uint cbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegDeleteValueW(nint hKey, string lpValueName);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(nint hKey);
}
#endif
