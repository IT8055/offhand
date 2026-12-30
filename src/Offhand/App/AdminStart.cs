using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Offhand.SignIn;

namespace Offhand.App;

/// <summary>
/// Starts Offhand as administrator when the user signs in, without a question from Windows each time. A scheduled
/// task does that. It starts the copy in Program Files, which only an administrator can change: with any other
/// copy, every program on the PC could put itself in its place and become administrator.
/// </summary>
static partial class AdminStart
{
    /// <summary>The first argument when the task starts the program.</summary>
    public const string FromTask = "--from-task";

    const string Folder = "Offhand", Unpack = "DOTNET_BUNDLE_EXTRACT_BASE_DIR";

    [GeneratedRegex(@"^S-1-(5-21|12-1)(-\d{1,10}){4}$")] private static partial Regex UserId();

    public static string CurrentUser => WindowsIdentity.GetCurrent().User!.Value;

    /// <summary>Only for a user who is an administrator. Others would have to start Offhand as somebody else.</summary>
    public static bool IsPossible { get; } = !File.Exists(Path.Combine(AppContext.BaseDirectory, "Offhand.dll"))
        && WindowsIdentity.GetCurrent().Claims.Any(c => c.Value == new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value);

    public static bool IsOn
    {
        get
        {
            try { return FindFolder(Connect()) is { } folder && (bool)folder.GetTask(Name(CurrentUser)).Enabled; }
            catch (Exception e) when (IsMissing(e)) { return false; }
        }
    }

    /// <summary>Windows starts another version than the one that runs now.</summary>
    public static bool IsOld
    {
        get
        {
            var (mine, theirs) = (Environment.ProcessPath!, SignInPlace.Installed.Program);
            if (mine.Equals(theirs, StringComparison.OrdinalIgnoreCase) || !File.Exists(theirs)) return false;
            return new FileInfo(mine).Length != new FileInfo(theirs).Length
                || FileVersionInfo.GetVersionInfo(mine).ProductVersion != FileVersionInfo.GetVersionInfo(theirs).ProductVersion;
        }
    }

    // With administrator rights

    /// <summary>Whether any user of this PC starts Offhand this way.</summary>
    public static bool IsUsed()
    {
        try { return FindFolder(Connect()) is { } folder && (int)folder.GetTasks(1).Count > 0; }
        catch (Exception e) when (IsMissing(e)) { return false; }
    }

    public static void Add(string user, string program)
    {
        if (!UserId().IsMatch(user)) throw new InvalidDataException("The request was not complete.");
        var service = Connect();
        var folder = FindFolder(service) ?? service.GetFolder(@"\").CreateFolder(Folder);
        // The user may see the task, so that Offhand can show whether it is on, but not change it.
        folder.RegisterTask(Name(user), Describe(user, program), 6 /* create or update */, null, null, 3 /* as the user who is signed in */,
            $"D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FR;;;{user})");
    }

    public static void Remove(string user)
    {
        var service = Connect();
        if (FindFolder(service) is not { } folder) return;
        try { folder.DeleteTask(Name(user), 0); }
        catch (Exception e) when (IsMissing(e)) { }
        if ((int)folder.GetTasks(1).Count == 0) service.GetFolder(@"\").DeleteFolder(Folder, 0);
    }

    internal static string Describe(string user, string program) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>Starts Offhand as administrator when you sign in. To stop that, open Settings in Offhand.</Description></RegistrationInfo>
          <Triggers><LogonTrigger><UserId>{user}</UserId></LogonTrigger></Triggers>
          <Principals><Principal id="User"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>5</Priority>
          </Settings>
          <Actions Context="User"><Exec><Command>"{SecurityElement.Escape(program)}"</Command><Arguments>{FromTask} --minimized</Arguments></Exec></Actions>
        </Task>
        """;

    /// <summary>
    /// Starts the program once more, now that it has administrator rights, with a folder to unpack its libraries
    /// to that only an administrator can change. Normally that is the temp folder, where any program can.
    /// </summary>
    public static int Continue(IEnumerable<string> arguments, string? program = null)
    {
        var start = new ProcessStartInfo(program ?? Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (Environment.IsPrivilegedProcess) start.Environment[Unpack] = SignInPlace.Installed.UnpackFolder;
        Process.Start(start)?.Dispose();
        return 0;
    }

    /// <summary>That folder is for this program, not for the ones it starts.</summary>
    public static void ForgetUnpackFolder() => Environment.SetEnvironmentVariable(Unpack, null);

    static string Name(string user) => "Start " + user;

    static dynamic Connect()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect();
        return service;
    }

    static dynamic? FindFolder(dynamic service)
    {
        try { return service.GetFolder(@"\" + Folder); }
        catch (Exception e) when (IsMissing(e)) { return null; }
    }

    static bool IsMissing(Exception e) => e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or COMException;
}
