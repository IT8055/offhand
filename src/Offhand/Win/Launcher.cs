using System.Diagnostics;

namespace Offhand.Win;

/// <summary>Opens programs, files, folders and links the way a double-click does.</summary>
static class Launcher
{
    static readonly Guid ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");

    /// <summary>
    /// What is opened gets the normal rights of the user, also when Offhand runs as administrator: a browser or
    /// a game should not become administrator because a button started it. Windows' desktop opens it then.
    /// </summary>
    public static void Open(string target, string arguments = "", string folder = "")
    {
        if (!Environment.IsPrivilegedProcess)
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Arguments = arguments, WorkingDirectory = folder })?.Dispose();
            return;
        }
        // The desktop reports a problem on the PC only, so find the usual one first.
        if (Path.IsPathRooted(target) && !File.Exists(target) && !Directory.Exists(target)) throw new FileNotFoundException($"{target} is not there any more.");
        ThroughDesktop(target, arguments, folder);
    }

    internal static void ThroughDesktop(string target, string arguments, string folder)
    {
        dynamic windows = Activator.CreateInstance(Type.GetTypeFromCLSID(ShellWindows, true)!)!;
        var handle = 0;
        var desktop = windows.FindWindowSW(0, 0, 8 /* the desktop */, ref handle, 1 /* its automation object */)
            ?? throw new InvalidOperationException("The Windows desktop does not answer.");
        desktop.Document.Application.ShellExecute(target, arguments, folder, "", 1);
    }
}
