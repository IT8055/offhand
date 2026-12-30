using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;
using Offhand.Server;
using Offhand.Win;

namespace Offhand.SignIn;

/// <summary>Something that turns messages from the sign-in panel into keys and mouse movement.</summary>
public interface IHands : IAsyncDisposable
{
    /// <summary>Name of the desktop that gets the input. Null while that is not known.</summary>
    string? Desktop { get; }
    event Action? Changed;

    /// <summary>Call when a device starts, and when it stops, using this.</summary>
    void Need(bool on);
    void Send(object command);
}

/// <summary>
/// Runs in the session that the monitor shows, started by the service. It alone touches the keyboard and mouse,
/// and it has no network connection: it does what comes in through a pipe that only the system can open.
/// </summary>
static class HandsProgram
{
    public static int Run(string pipeName)
    {
        if (Environment.IsPrivilegedProcess) Log.Start(SignInPlace.Installed.Folder);
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        pipe.Connect(10_000);
        using var lines = new PipeLines(pipe);
        using var todo = new BlockingCollection<JsonElement>(1000);
        // A thread of its own: Windows only moves a thread to another desktop when it has never had a window.
        var worker = new Thread(() => Work(todo, desktop => lines.WriteAsync(new { Desktop = desktop }).Wait(2000))) { IsBackground = true };
        worker.Start();
        try
        {
            while (lines.ReadAsync().GetAwaiter().GetResult() is { } command) todo.Add(command);
        }
        catch (IOException) { } // the service stopped
        todo.CompleteAdding();
        worker.Join(2000);
        return 0;
    }

    static void Work(BlockingCollection<JsonElement> todo, Action<string> report)
    {
        var input = new InputInjector();
        var pointer = new PointerSteps();
        nint current = 0;
        string? name = null;
        try
        {
            while (!todo.IsCompleted)
            {
                var got = todo.TryTake(out var command, 250);
                Follow();
                if (!got) continue;
                try { Do(command, input, pointer); }
                catch (Exception e) { Log.Write("Sign-in input: " + e.GetType().Name); } // never what was typed
            }
        }
        catch (Exception e) when (e is IOException or AggregateException or ObjectDisposedException) { }
        input.ReleaseAll();

        // The sign-in screen and approval prompts are on a desktop of their own. Input goes to the desktop this
        // thread is on, so it moves along with what the monitor shows.
        void Follow()
        {
            var desktop = SecureScreen.OpenInputDesktop(0, false, 0x10000000 /* GENERIC_ALL */);
            if (desktop == 0) return;
            var now = SecureScreen.Name(desktop);
            if (now == name || !SecureScreen.SetThreadDesktop(desktop)) { SecureScreen.CloseDesktop(desktop); return; }
            if (current != 0) SecureScreen.CloseDesktop(current);
            current = desktop;
            name = now;
            input.RealKeys = now == "Winlogon";
            report(now ?? "");
        }
    }

    internal static void Do(JsonElement m, InputInjector input, PointerSteps pointer)
    {
        switch (m.Text("t"))
        {
            case "type": input.Edit(m.Whole("back", 0, 5000), m.Text("text")); break;
            case "key": input.Key(m.Text("o")); break;
            case "move": input.Move(pointer.X(m.Distance("x")), pointer.Y(m.Distance("y"))); break;
            case "wheel":
                if (m.Distance("y") is var y and not 0) input.Scroll(y, false, []);
                if (m.Distance("x") is var x and not 0) input.Scroll(x, true, []);
                break;
            case "click": input.Click(m.Text("o") == "right" ? "right" : "left", []); break;
            case "down": input.MouseButton("left", true); break;
            case "up": input.MouseButton("left", false); break;
        }
    }
}

/// <summary>Keeps the part of a pixel that is left over, so slow movements are not lost.</summary>
sealed class PointerSteps
{
    double _x, _y;
    public int X(double by) => Whole(ref _x, by);
    public int Y(double by) => Whole(ref _y, by);

    static int Whole(ref double rest, double by)
    {
        rest += by;
        var whole = (int)Math.Truncate(rest);
        rest -= whole;
        return whole;
    }
}

/// <summary>
/// Keeps the program above running in the session on the monitor, but only while a device uses the sign-in panel.
/// <paramref name="start"/> starts it with the name of its pipe, in a session.
/// </summary>
sealed class HandsLink(Func<string, uint, Process> start) : IHands
{
    readonly Channel<object> _todo = Channel.CreateBounded<object>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });
    readonly SemaphoreSlim _wake = new(0, 1);
    readonly CancellationTokenSource _stop = new();
    Task? _running;
    int _users;
    long _lastUse;

    public string? Desktop { get; private set; }
    public event Action? Changed;

    static readonly TimeSpan StayFor = TimeSpan.FromSeconds(30);

    bool IsNeeded => Volatile.Read(ref _users) > 0 || Environment.TickCount64 - Volatile.Read(ref _lastUse) < StayFor.TotalMilliseconds;

    public void Need(bool on)
    {
        Volatile.Write(ref _lastUse, Environment.TickCount64);
        if (!on) { Interlocked.Decrement(ref _users); return; }
        Interlocked.Increment(ref _users);
        lock (_stop) _running ??= Task.Run(RunAsync);
        try { _wake.Release(); }
        catch (SemaphoreFullException) { }
    }

    public void Send(object command) => _todo.Writer.TryWrite(command);

    async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                if (!IsNeeded) await _wake.WaitAsync(_stop.Token);
                var session = SecureScreen.WTSGetActiveConsoleSessionId();
                if (session == uint.MaxValue) { await Task.Delay(500, _stop.Token); continue; } // the monitor changes to another session
                await UseAsync(session);
            }
            catch (OperationCanceledException) { if (!_stop.IsCancellationRequested) Log.Write("The sign-in input program did not answer."); }
            catch (Exception e)
            {
                Log.Write("Sign-in input program: " + e);
                await Task.Delay(1000);
            }
            Set(null);
            while (_todo.Reader.TryRead(out _)) { } // what was meant for one session must not end up in another
        }
    }

    async Task UseAsync(uint session)
    {
        var name = "offhand-hands-" + Guid.NewGuid().ToString("N");
        // Without other names, only the account of the service itself can open the pipe.
        await using var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, PipeLines.For());
        using var process = start(name, session);
        try
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                limit.CancelAfter(20_000);
                await pipe.WaitForConnectionAsync(limit.Token);
            }
            using var lines = new PipeLines(pipe);
            using var over = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            var tasks = new[] { WriteAsync(lines, over.Token), ReadAsync(lines, over.Token), WatchAsync(session, process, over.Token) };
            await Task.WhenAny(tasks);
            await over.CancelAsync();
            try { await Task.WhenAll(tasks); }
            catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException) { }
        }
        finally
        {
            await pipe.DisposeAsync(); // tells it to stop
            if (!process.WaitForExit(2000)) process.Kill();
        }
    }

    async Task WriteAsync(PipeLines lines, CancellationToken cancel)
    {
        await foreach (var command in _todo.Reader.ReadAllAsync(cancel)) await lines.WriteAsync(command, cancel);
    }

    async Task ReadAsync(PipeLines lines, CancellationToken cancel)
    {
        while (await lines.ReadAsync(cancel) is { } m) Set(m.Text("desktop"));
    }

    async Task WatchAsync(uint session, Process process, CancellationToken cancel)
    {
        while (IsNeeded && !process.HasExited && SecureScreen.WTSGetActiveConsoleSessionId() == session) await Task.Delay(400, cancel);
    }

    void Set(string? desktop)
    {
        if (desktop == Desktop) return;
        Desktop = desktop;
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_running is { } running) await running;
    }
}
