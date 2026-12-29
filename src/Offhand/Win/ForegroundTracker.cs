namespace Offhand.Win;

/// <summary>The program in front, as far as the deck is concerned.</summary>
public sealed record FocusedApp(nint Window, uint Pid, string? Exe, string? Path, string Title, bool Elevated)
{
    public static readonly FocusedApp None = new(0, 0, null, null, "", false);
}

/// <summary>
/// Watches which window has focus. Windows that belong to Offhand itself, browser tabs that show the
/// deck, and shell pop-ups (task switcher, Start, notifications) do not count as a change of program.
/// Must be created on a thread with a message loop.
/// </summary>
public sealed class ForegroundTracker : IDisposable
{
    /// <summary>The deck page sets this title, so a deck open in a browser on this PC can be recognised.</summary>
    public const string DeckTitle = "Offhand Deck";

    static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "textinputhost.exe", "shellexperiencehost.exe", "searchhost.exe", "startmenuexperiencehost.exe", "lockapp.exe",
        "shellhost.exe", "searchapp.exe", "logonui.exe", "screenclippinghost.exe", "powertoys.powerlauncher.exe", "consent.exe",
    };

    static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "TaskSwitcherWnd", "TaskManagerWindowPreview", "#32768",
    };

    readonly Native.WinEventProc _callback;
    readonly nint _foregroundHook;
    readonly System.Windows.Forms.Timer _timer;
    nint _lastWindow = -1;
    string _lastTitle = "";

    public FocusedApp Current { get; private set; } = FocusedApp.None;

    /// <summary>True while the Offhand editor is in front.</summary>
    public bool EditorInFront { get; private set; }

    public event Action? Changed;

    public ForegroundTracker()
    {
        _callback = (_, _, _, _, _, _, _) => Check();
        _foregroundHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, 0, _callback, 0, 0, 0);
        // The timer catches title changes and anything the hook misses.
        _timer = new System.Windows.Forms.Timer { Interval = 350 };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
        Check();
    }

    void Check()
    {
        var window = Native.GetForegroundWindow();
        if (window == 0) return;
        var title = Native.Title(window);
        if (window == _lastWindow && title == _lastTitle) return;
        _lastWindow = window;
        _lastTitle = title;

        Native.GetWindowThreadProcessId(window, out var pid);
        var isSelf = pid == Environment.ProcessId;
        var editorWas = EditorInFront;
        EditorInFront = isSelf && !IsDeckTitle(title);
        if (isSelf || IsDeckTitle(title))
        {
            if (editorWas != EditorInFront) Changed?.Invoke();
            return;
        }

        if (Identify(window, pid, title) is not { } app)
        {
            if (editorWas) Changed?.Invoke();
            return;
        }
        var changed = editorWas || app.Exe != Current.Exe || app.Title != Current.Title || app.Window != Current.Window;
        Current = app;
        if (changed) Changed?.Invoke();
    }

    public static bool IsDeckTitle(string title) => title.StartsWith(DeckTitle, StringComparison.Ordinal);

    /// <summary>The program behind a window. Store apps are hosted by Windows: the real program owns a child window.</summary>
    internal static (uint Pid, string? Path, bool Elevated) ProgramOf(nint window, uint pid)
    {
        var (path, elevated) = Native.Describe(pid);
        if (path is null || !path.EndsWith(@"\ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return (pid, path, elevated);
        uint real = 0;
        Native.EnumChildWindows(window, (child, _) =>
        {
            Native.GetWindowThreadProcessId(child, out var childPid);
            if (childPid == pid) return true;
            real = childPid;
            return false;
        }, 0);
        if (real == 0) return (pid, path, elevated);
        var hosted = Native.Describe(real);
        return (real, hosted.Path ?? path, hosted.Elevated);
    }

    static FocusedApp? Identify(nint window, uint pid, string title)
    {
        var cls = Native.ClassName(window);
        if (ShellClasses.Contains(cls)) return null;

        (pid, var path, var elevated) = ProgramOf(window, pid);
        var exe = path is null ? null : Path.GetFileName(path).ToLowerInvariant();
        if (exe is not null && ShellProcesses.Contains(exe)) return null;
        if (cls is "Progman" or "WorkerW") exe = "desktop";
        return new FocusedApp(window, pid, exe, path, title, elevated);
    }

    /// <summary>
    /// When the deck was clicked on this PC it has taken focus. This gives focus back to the program the
    /// user was working in, so the shortcut lands there. Returns false when there is nothing to send to.
    /// </summary>
    public bool RestoreTarget()
    {
        var front = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(front, out var pid);
        if (pid != Environment.ProcessId && !IsDeckTitle(Native.Title(front))) return true;
        var target = Current.Window;
        return target != 0 && Native.IsWindow(target) && Activate(target);
    }

    public static bool Activate(nint window)
    {
        if (Native.IsIconic(window)) Native.ShowWindow(window, Native.SW_RESTORE);
        // Windows only lets the process with the latest input change the front window.
        Native.SendInput(1, [default], System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
        Native.SetForegroundWindow(window);
        for (var i = 0; i < 25; i++)
        {
            if (Native.GetForegroundWindow() == window) return true;
            if (i == 8)
            {
                var other = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _);
                var mine = Native.GetCurrentThreadId();
                Native.AttachThreadInput(mine, other, true);
                Native.BringWindowToTop(window);
                Native.SetForegroundWindow(window);
                Native.AttachThreadInput(mine, other, false);
            }
            Thread.Sleep(10);
        }
        return Native.GetForegroundWindow() == window;
    }

    public void Dispose()
    {
        _timer.Dispose();
        Native.UnhookWinEvent(_foregroundHook);
        GC.KeepAlive(_callback);
    }
}
