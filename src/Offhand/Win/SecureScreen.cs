using System.Runtime.InteropServices;
using System.Text;

namespace Offhand.Win;

/// <summary>What the monitor shows: the desktop, or one of the two screens Windows keeps away from programs.</summary>
public enum PcScreen { Desktop, SignIn, Approval }

/// <summary>Tells whether Windows shows its sign-in screen or an approval prompt.</summary>
static class SecureScreen
{
    /// <summary>The screen people see in a session. A program without system rights cannot open the desktop of a secure screen, which is also an answer.</summary>
    public static PcScreen Of(uint session, string? desktop) =>
        IsSignIn(session) ? PcScreen.SignIn : desktop is null or "Winlogon" ? PcScreen.Approval : PcScreen.Desktop;

    /// <summary>Name of the desktop that gets keyboard and mouse input now, or null when it is not ours to see.</summary>
    public static string? InputDesktop()
    {
        var desktop = OpenInputDesktop(0, false, 1 /* DESKTOP_READOBJECTS */);
        if (desktop == 0) return null;
        try { return Name(desktop); }
        finally { CloseDesktop(desktop); }
    }

    public static string? Name(nint desktop)
    {
        var name = new StringBuilder(128);
        return GetUserObjectInformationW(desktop, 2 /* UOI_NAME */, name, name.Capacity * 2, out _) ? name.ToString() : null;
    }

    /// <summary>True when a session is locked, or when nobody is signed in to it.</summary>
    public static bool IsSignIn(uint session)
    {
        const int sessionInfoEx = 25, active = 0, locked = 0;
        if (!WTSQuerySessionInformationW(0, session, sessionInfoEx, out var info, out var size)) return false;
        try
        {
            // WTSINFOEXW: Level, then at byte 8 the session id, its state and its flags.
            if (size < 20 || Marshal.ReadInt32(info) != 1) return false;
            return Marshal.ReadInt32(info, 12) != active || Marshal.ReadInt32(info, 16) == locked;
        }
        finally { WTSFreeMemory(info); }
    }

    [DllImport("user32.dll", SetLastError = true)] public static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll")] public static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetUserObjectInformationW(nint handle, int index, StringBuilder info, int bytes, out int needed);
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool WTSQuerySessionInformationW(nint server, uint session, int what, out nint info, out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(nint memory);
    [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
}
