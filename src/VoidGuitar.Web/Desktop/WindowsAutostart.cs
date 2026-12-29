#if WINDOWS
using Microsoft.Win32;

namespace VoidGuitar.Web.Desktop;

internal static class WindowsAutostart
{
    private const string RUN_KEY_PATH = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string VALUE_NAME = "VoidGuitar";

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RUN_KEY_PATH, writable: false);
            string? value = key?.GetValue(VALUE_NAME) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RUN_KEY_PATH, writable: true);
        if (key is null)
        {
            return;
        }

        if (enabled)
        {
            string? processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath))
            {
                return;
            }

            key.SetValue(VALUE_NAME, $"\"{processPath}\" --autostart", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(VALUE_NAME, throwOnMissingValue: false);
        }
    }
}
#endif
