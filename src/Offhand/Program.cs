using System.Diagnostics;
using Offhand.App;
using Offhand.Server;

namespace Offhand;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var options = AppOptions.Parse(args);
        if (options.After is { } previous)
            try { Process.GetProcessById(previous).WaitForExit(8000); }
            catch (ArgumentException) { } // already closed

        using var single = new Mutex(true, options.InstanceName, out var first);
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
}
