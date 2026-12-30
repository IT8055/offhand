using Microsoft.Win32;
using Offhand.SignIn;

namespace Offhand.App;

/// <summary>Starts Offhand with Windows, for this user only.</summary>
static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static readonly SemaphoreSlim Changing = new(1, 1);

    public static bool IsOn => HasEntry || AdminStart.IsOn;

    static bool HasEntry
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("Offhand") is string value && value.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Returns null when it worked, or what went wrong. Windows asks for approval when it is about administrator
    /// rights. The copy that has them then starts at once, and waits for this one to close.
    /// </summary>
    public static async Task<string?> SetAsync(bool on, bool admin, int port)
    {
        if (!await Changing.WaitAsync(0)) return "Windows is still asking about another change.";
        try
        {
            admin &= on;
            if (admin || AdminStart.IsOn)
            {
                var request = new SetupRequest(admin ? SetupRequest.AdminStart : SetupRequest.NoAdminStart, port, User: AdminStart.CurrentUser,
                    After: admin && !Environment.IsPrivilegedProcess ? Environment.ProcessId : null);
                if (await SignInSetup.AskAsync(SignInPlace.Installed, request) is { } problem) return problem;
            }
            SetEntry(on && !admin); // never both
            return null;
        }
        finally { Changing.Release(); }
    }

    static void SetEntry(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (on) key.SetValue("Offhand", $"\"{Environment.ProcessPath}\" --minimized");
        else key.DeleteValue("Offhand", false);
    }
}
