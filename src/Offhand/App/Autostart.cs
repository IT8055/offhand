using Microsoft.Win32;

namespace Offhand.App;

/// <summary>Starts Offhand with Windows, for this user only.</summary>
static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("Offhand") is string value && value.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (on) key.SetValue("Offhand", $"\"{Environment.ProcessPath}\" --minimized");
        else key.DeleteValue("Offhand", false);
    }
}
