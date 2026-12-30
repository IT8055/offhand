using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Offhand.Model;
using Offhand.Server;
using Offhand.Win;

namespace Offhand.SignIn;

/// <summary>
/// The normal program's side of the sign-in service. It has no rights there: it learns which devices may sign in,
/// tells those when Windows shows a screen they are needed for, and passes a new key on to the device it is for.
/// </summary>
public sealed class SignInLink : IDisposable
{
    readonly SignInPlace _place;
    readonly CancellationTokenSource _stop = new();
    readonly ConcurrentDictionary<string, TaskCompletionSource<string?>> _deliveries = new();
    readonly TaskCompletionSource _firstTry = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly SemaphoreSlim _setup = new(1, 1);
    PipeLines? _lines;
    HashSet<string> _allowed = [];

    public SignInLink(SignInPlace place)
    {
        _place = place;
        _ = Task.Run(ConnectAsync);
        _ = Task.Run(WatchAsync);
    }

    /// <summary>The service runs and answers.</summary>
    public bool IsOn { get; private set; }
    public bool IsInstalled => _place.Exists;
    public int Version { get; private set; }
    public int DeckPort { get; private set; }
    public int? PanelPort => IsOn ? SignInPlace.PanelPort(DeckPort) : null;

    /// <summary>"signin", "approval", "admin" for a program that ignores input from this one, or nothing.</summary>
    public string Screen { get; private set; } = "";

    /// <summary>Raised when something changed that devices or the editor show.</summary>
    public event Action? Changed;

    public bool MaySignIn(string deviceId) => IsOn && _allowed.Contains(deviceId);

    /// <summary>Completes when the service has made room on Offhand's port, or is not there.</summary>
    public Task ReadyAsync() => _firstTry.Task.WaitAsync(TimeSpan.FromSeconds(6)).ContinueWith(_ => { }, TaskScheduler.Default);

    async Task ConnectAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                if (_place.Exists)
                {
                    await using var pipe = new NamedPipeClientStream(".", _place.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                    await pipe.ConnectAsync(3000, _stop.Token);
                    using var lines = _lines = new PipeLines(pipe);
                    while (await lines.ReadAsync(_stop.Token) is { } m)
                    {
                        if (m.Text("t") != "status") continue;
                        Version = m.Whole("version", 0, 10_000);
                        DeckPort = m.Whole("port", 1025, 65535);
                        _allowed = [.. m.GetProperty("devices").EnumerateArray().Select(d => d.GetString() ?? "")];
                        IsOn = m.Flag("ready");
                        _firstTry.TrySetResult();
                        Changed?.Invoke();
                    }
                }
            }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or ObjectDisposedException) { }
            catch (Exception e) { Log.Write("Sign-in link: " + e); }
            _lines = null;
            _firstTry.TrySetResult();
            if (IsOn) { IsOn = false; _allowed = []; Changed?.Invoke(); }
            try { await Task.Delay(1500, _stop.Token); }
            catch (OperationCanceledException) { }
        }
    }

    async Task WatchAsync()
    {
        var session = (uint)Process.GetCurrentProcess().SessionId;
        var before = "";
        while (!_stop.IsCancellationRequested)
        {
            try { await Task.Delay(250, _stop.Token); }
            catch (OperationCanceledException) { return; }
            var now = !IsOn || _allowed.Count == 0 ? "" : See(session);
            // Twice the same: while Windows changes from one to the other, the first answer can be wrong.
            if (now != before) { before = now; continue; }
            if (now == Screen) continue;
            Screen = now;
            Changed?.Invoke();
        }
    }

    string See(uint session)
    {
        var screen = SecureScreen.Of(session, SecureScreen.InputDesktop());
        if (screen != PcScreen.Desktop) return SignInHost.Name(screen);
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var pid);
        var (path, elevated) = Native.Describe(pid);
        // Windows can be set to show approval prompts on the normal desktop. They still ignore other programs.
        if (path is not null && path.EndsWith(@"\consent.exe", StringComparison.OrdinalIgnoreCase)) return "approval";
        return elevated && !Environment.IsPrivilegedProcess ? "admin" : "";
    }

    /// <summary>
    /// Lets a device sign in. Its new key goes to the service, and with <paramref name="deliver"/> to the device.
    /// It is not kept here. Returns null when it worked, or what went wrong.
    /// </summary>
    public async Task<string?> AllowAsync(PairedDevice device, int port, Func<int, string, bool> deliver)
    {
        if (!await _setup.WaitAsync(0)) return "Windows is still asking about another change.";
        try
        {
            var key = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            if (await SignInSetup.AskAsync(_place, new SetupRequest(SetupRequest.Allow, port, new SignInDevice { Id = device.Id, Name = device.Name, Key = key })) is { } problem) return problem;
            for (var i = 0; i < 40 && !MaySignIn(device.Id); i++) await Task.Delay(250);
            if (!MaySignIn(device.Id)) return "The sign-in service was added, but does not answer yet. Switch this off and on again.";

            var failed = await DeliverAsync(device, () => deliver(SignInPlace.PanelPort(port), key));
            // Without its key the device cannot sign in, so it must not look as if it could.
            if (failed is not null) await ForgetAsync(device.Id);
            return failed;
        }
        finally { _setup.Release(); }
    }

    async Task<string?> DeliverAsync(PairedDevice device, Func<bool> send)
    {
        var answer = _deliveries[device.Id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try { return send() ? await answer.Task.WaitAsync(TimeSpan.FromSeconds(15)) : $"{device.Name} is not connected any more. Open Offhand on it, then switch this on again."; }
        catch (TimeoutException) { return $"{device.Name} did not answer. Close Offhand on it, open it again and keep its screen on. Then switch this on again."; }
        finally { _deliveries.TryRemove(device.Id, out _); }
    }

    /// <summary>The device says whether the panel works with its new key.</summary>
    public void Delivered(string deviceId, bool works)
    {
        if (_deliveries.TryGetValue(deviceId, out var waiting))
            waiting.TrySetResult(works ? null : $"The device cannot reach port {PanelPort} on this PC. A firewall may be in the way.");
    }

    /// <summary>Takes the right to sign in away. Returns false when the service could not be told, so its key is still there.</summary>
    public async Task<bool> ForgetAsync(string deviceId)
    {
        if (!IsOn || _lines is not { } lines) return !IsInstalled;
        if (!MaySignIn(deviceId)) return true;
        try { await lines.WriteAsync(new { T = "forget", Id = deviceId }, _stop.Token); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { return false; }
        for (var i = 0; i < 20 && MaySignIn(deviceId); i++) await Task.Delay(100);
        return !MaySignIn(deviceId);
    }

    public async Task<string?> SetupAsync(string what, int port)
    {
        if (!await _setup.WaitAsync(0)) return "Windows is still asking about another change.";
        try { return await SignInSetup.AskAsync(_place, new SetupRequest(what, port)); }
        finally { _setup.Release(); }
    }

    public void Dispose() => _stop.Cancel();
}
