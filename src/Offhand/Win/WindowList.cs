namespace Offhand.Win;

public sealed record OpenWindow(nint Handle, string Title, string Exe, string Path);

/// <summary>Lists, activates and arranges top-level windows.</summary>
public static class WindowList
{
    const uint GW_OWNER = 4;
    const int DWMWA_CLOAKED = 14;

    /// <summary>The windows you would see in Alt+Tab, front to back.</summary>
    public static List<OpenWindow> All()
    {
        var windows = new List<OpenWindow>();
        Native.EnumWindows((hwnd, _) =>
        {
            if (!Native.IsWindowVisible(hwnd)) return true;
            var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
            if ((ex & Native.WS_EX_TOOLWINDOW) != 0 || (ex & Native.WS_EX_NOACTIVATE) != 0) return true;
            if (Native.GetWindow(hwnd, GW_OWNER) != 0 && (ex & Native.WS_EX_APPWINDOW) == 0) return true;
            if (Native.DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, 4) == 0 && cloaked != 0) return true;
            var title = Native.Title(hwnd);
            if (title.Length == 0 || ForegroundTracker.IsDeckTitle(title)) return true;
            if (Native.ClassName(hwnd) is "Progman" or "WorkerW") return true;
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == Environment.ProcessId) return true;
            if (ForegroundTracker.ProgramOf(hwnd, pid).Path is not { } path) return true;
            windows.Add(new OpenWindow(hwnd, title, Path.GetFileName(path).ToLowerInvariant(), path));
            return true;
        }, 0);
        return windows;
    }

    /// <summary>Brings a program to the front. If it is already there, moves on to its next window.</summary>
    public static bool FocusApp(string exe)
    {
        var windows = All().Where(w => w.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)).ToList();
        if (windows.Count == 0) return false;
        var front = Native.GetForegroundWindow();
        var next = windows[0].Handle == front ? windows[^1] : windows[0];
        return ForegroundTracker.Activate(next.Handle);
    }

    public static void Minimize(nint hwnd) => Native.ShowWindow(hwnd, Native.SW_MINIMIZE);

    public static void ToggleMaximize(nint hwnd) => Native.ShowWindow(hwnd, Native.IsZoomed(hwnd) ? Native.SW_RESTORE : Native.SW_MAXIMIZE);

    public static void Close(nint hwnd) => Native.PostMessageW(hwnd, Native.WM_CLOSE, 0, 0);

    public static bool IsOnTop(nint hwnd) => ((long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0;

    public static void ToggleOnTop(nint hwnd) =>
        Native.SetWindowPos(hwnd, IsOnTop(hwnd) ? -2 : -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
}
