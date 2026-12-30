using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Offhand.App;
using Offhand.Server;

namespace Offhand;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (SignIn.SignInCommands.Run(args) is { } done) return done;
        AdminStart.ForgetUnpackFolder();
        var options = AppOptions.Parse(args);
        if (options.After is { } previous)
            try { Process.GetProcessById(previous).WaitForExit(8000); }
            catch (ArgumentException) { } // already closed

        using var single = MutexAcl.Create(true, options.InstanceName, out var first, Shared<MutexSecurity, MutexAccessRule>(new(), user => new(user, MutexRights.FullControl, AccessControlType.Allow)));
        if (!first)
        {
            if (EventWaitHandle.TryOpenExisting(options.InstanceName + "-show", out var show))
                using (show) show.Set();
            return 0;
        }

        Log.Start(options.DataFolder);
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance); // command line output
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Unhandled: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("Task: " + e.Exception); e.SetObserved(); };
        Application.ThreadException += (_, e) => Log.Write("UI: " + e.Exception);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Assets.DevFolder = options.WebFolder;

        Application.Run(new TrayApp(options));
        return 0;
    }

    /// <summary>
    /// Lets the user open something that this program shares by name. Without it, a copy that runs as administrator
    /// is closed to one that does not, and starting Offhand again could not find it.
    /// </summary>
    public static TSecurity Shared<TSecurity, TRule>(TSecurity security, Func<SecurityIdentifier, TRule> rule) where TSecurity : NativeObjectSecurity where TRule : AccessRule
    {
        security.ModifyAccessRule(AccessControlModification.Add, rule(WindowsIdentity.GetCurrent().User!), out _);
        return security;
    }
}
