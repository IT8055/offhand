using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;

namespace Offhand.SignIn;

/// <summary>The Windows service around <see cref="SignInHost"/>.</summary>
sealed class SignInService : ServiceBase
{
    SignInHost? _host;

    public SignInService()
    {
        ServiceName = SignInPlace.ServiceName;
        CanShutdown = true;
    }

    protected override void OnStart(string[] args)
    {
        Log.Start(SignInPlace.Installed.Folder);
        _host = new SignInHost(SignInPlace.Installed, new HandsLink(StartInSession), false);
        _host.Start();
    }

    protected override void OnStop()
    {
        RequestAdditionalTime(TimeSpan.FromSeconds(8));
        if (_host is { } host) Task.Run(async () => await host.DisposeAsync()).Wait(7000);
    }

    protected override void OnShutdown() => OnStop();

    /// <summary>
    /// Starts this program again with system rights, but in the session that the monitor shows. A service has a
    /// session of its own, and Windows does not let it reach the screen from there.
    /// </summary>
    static Process StartInSession(string pipeName, uint session)
    {
        nint self = 0, token = 0;
        try
        {
            Must(OpenProcessToken(Process.GetCurrentProcess().Handle, 0x000A /* duplicate, query */, out self));
            Must(DuplicateTokenEx(self, 0x02000000 /* MAXIMUM_ALLOWED */, 0, 2, 1 /* TokenPrimary */, out token));
            Must(SetTokenInformation(token, 12 /* TokenSessionId */, ref session, sizeof(uint)));
            var start = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"winsta0\default" };
            var program = SignInPlace.Installed.Program;
            var command = new StringBuilder($"\"{program}\" {SignInCommands.Hands} {pipeName}");
            // It gets the environment of the service, with the folder that is safe to unpack to.
            Must(CreateProcessAsUserW(token, program, command, 0, 0, false, 0x08000000 /* CREATE_NO_WINDOW */, 0, SignInPlace.Installed.Folder, ref start, out var made));
            try { return Process.GetProcessById(made.dwProcessId); }
            finally { CloseHandle(made.hThread); CloseHandle(made.hProcess); }
        }
        finally
        {
            if (token != 0) CloseHandle(token);
            if (self != 0) CloseHandle(self);
        }
    }

    static void Must(bool done) { if (!done) throw new Win32Exception(); }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public nint lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public nint hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(nint token, uint access, nint attributes, int level, int type, out nint copy);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(nint token, int what, ref uint value, int size);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessAsUserW(nint token, string program, StringBuilder command, nint process, nint thread, bool inherit, uint flags, nint environment, string folder, ref STARTUPINFO start, out PROCESS_INFORMATION made);
}

/// <summary>The other ways this program can be started. Null means: start normally.</summary>
static class SignInCommands
{
    public const string Service = "--signin-service", Hands = "--signin-hands", Setup = "--signin-setup", TestHost = "--signin-test-host";

    public static int? Run(string[] args)
    {
        switch (args)
        {
            case [Service]:
                ServiceBase.Run(new SignInService());
                return 0;
            case [Hands, var pipe]:
                return HandsProgram.Run(pipe);
            case [Setup, var pipe]:
                return SignInSetup.RunElevated(pipe);
            case [App.AdminStart.FromTask, .. var rest]:
                return App.AdminStart.Continue(rest);
            case [TestHost, var folder, .. var rest]:
                return RunTestHost(folder, rest);
            default:
                return null;
        }
    }

    /// <summary>
    /// For development: the service as a normal program, on this PC only, with its keys in another folder. With
    /// "--dry" the input is written to a file there instead of being used, and the file "desktop" there says which
    /// desktop to report. Runs until the file "stop" appears.
    /// </summary>
    static int RunTestHost(string folder, string[] options)
    {
        Log.Start(folder);
        if (options is [.., "--www", var web]) Server.Assets.DevFolder = web;
        IHands hands = options.Contains("--dry") ? new DryHands(folder) : new HandsLink((pipe, _) =>
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { Hands, pipe }, UseShellExecute = false })!);
        var host = new SignInHost(new SignInPlace(folder, false), hands, true);
        host.Start();
        while (!File.Exists(Path.Combine(folder, "stop"))) Thread.Sleep(200);
        host.DisposeAsync().AsTask().Wait(8000);
        return 0;
    }

    sealed class DryHands(string folder) : IHands
    {
        public string? Desktop => File.Exists(Path.Combine(folder, "desktop")) ? File.ReadAllText(Path.Combine(folder, "desktop")) : "Default";
        public event Action? Changed { add { } remove { } }
        public void Need(bool on) { }
        public void Send(object command) { lock (folder) File.AppendAllText(Path.Combine(folder, "input.log"), System.Text.Json.JsonSerializer.Serialize(command, Model.Json.Options) + "\n"); }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
