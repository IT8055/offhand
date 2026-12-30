using System.IO.Pipes;
using System.Net.WebSockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Channels;
using Offhand.Server;
using Offhand.Win;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Offhand.SignIn;

/// <summary>
/// What the sign-in service does, for as long as Windows runs:
/// it serves the sign-in panel, on a port of its own, to devices that hold a sign-in key;
/// and while nobody runs Offhand it answers on Offhand's port too, so that a phone finds the panel after a restart.
/// </summary>
public sealed class SignInHost(SignInPlace place, IHands hands, bool localOnly) : IAsyncDisposable
{
    readonly SignInKeys _keys = new(place);
    readonly AttemptLimit _attempts = new();
    readonly CancellationTokenSource _stop = new();
    readonly SemaphoreSlim _changing = new(1, 1);
    readonly List<Task> _loops = [];
    WebApplication? _panel, _standIn;
    CancellationTokenSource? _standInOver;
    int _panelPort, _standInPort, _programs;
    long _nextStandIn;

    public void Start()
    {
        _loops.Add(Task.Run(() => KeepAsync(KeepPagesAsync)));
        _loops.Add(Task.Run(() => KeepAsync(ServeProgramsAsync)));
    }

    /// <summary>Starts a loop again if it fails. The next try may work, for example when a port is free again.</summary>
    async Task KeepAsync(Func<CancellationToken, Task> loop)
    {
        var said = "";
        while (!_stop.IsCancellationRequested)
        {
            try { await loop(_stop.Token); }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                if (said != e.Message) Log.Write("Sign-in service: " + e.Message); // once: it can go on for days
                said = e.Message;
                await Task.Delay(3000);
            }
        }
    }

    async Task KeepPagesAsync(CancellationToken cancel)
    {
        while (true)
        {
            await SetPagesAsync();
            await Task.Delay(2000, cancel);
        }
    }

    /// <summary>Starts and stops the two web servers as needed.</summary>
    async Task SetPagesAsync(bool now = false)
    {
        await _changing.WaitAsync();
        try
        {
            var port = _keys.Port;
            if (_panel is not null && _panelPort != SignInPlace.PanelPort(port)) { await StopAsync(_panel); _panel = null; }
            if (_panel is null)
            {
                _panelPort = SignInPlace.PanelPort(port);
                _panel = await StartAsync(BuildPanel(_panelPort, port));
            }
            var wanted = Volatile.Read(ref _programs) == 0 && !_stop.IsCancellationRequested;
            if (_standIn is not null && (!wanted || _standInPort != port))
            {
                await _standInOver!.CancelAsync();
                await StopAsync(_standIn);
                _standIn = null;
            }
            if (_standIn is null && wanted && (Environment.TickCount64 >= _nextStandIn || now))
            {
                _standInOver = new CancellationTokenSource();
                _standInPort = port;
                try { _standIn = await StartAsync(BuildStandIn(port, _standInOver.Token)); }
                catch (IOException) { _nextStandIn = Environment.TickCount64 + 10_000; } // another program has it
            }
        }
        finally { _changing.Release(); }
    }

    static async Task<WebApplication> StartAsync(WebApplication app)
    {
        try { await app.StartAsync(); return app; }
        catch { await app.DisposeAsync(); throw; }
    }

    static async Task StopAsync(WebApplication app)
    {
        using var limit = new CancellationTokenSource(700);
        try { await app.StopAsync(limit.Token); }
        catch (OperationCanceledException) { }
        await app.DisposeAsync();
    }

    static void Tight(Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerLimits limits)
    {
        limits.MaxRequestBodySize = 1024;
        limits.MaxConcurrentConnections = 100;
        limits.MaxConcurrentUpgradedConnections = 24;
        limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
    }

    static void HomeOnly(WebApplication app) => app.Use((context, next) =>
    {
        if (Network.IsHome(context.Connection.RemoteIpAddress)) return next();
        context.Response.StatusCode = 403;
        return Task.CompletedTask;
    });

    WebApplication BuildPanel(int port, int deckPort)
    {
        // Only the deck page may show the panel in a frame.
        var app = WebPages.Build(port, localOnly, context => $"frame-ancestors http://{context.Request.Host.Host}:{deckPort}", Tight);
        HomeOnly(app);
        WebPages.MapSocket(app, AcceptAsync);
        WebPages.MapIcons(app);
        WebPages.MapFiles(app, (path, _) => path == "" ? "signin.html" : path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ? null : path);
        return app;
    }

    /// <summary>The deck page without a deck. It says that only the sign-in panel is there.</summary>
    WebApplication BuildStandIn(int port, CancellationToken over)
    {
        var panel = SignInPlace.PanelPort(port);
        var app = WebPages.Build(port, localOnly, context => WebPages.AllowFrame(context, panel), Tight);
        HomeOnly(app);
        WebPages.MapSocket(app, async context =>
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            using var wire = new Wire(socket, "");
            using var end = CancellationTokenSource.CreateLinkedTokenSource(over, context.RequestAborted);
            try
            {
                await wire.WriteAsync(new { T = "standin", Port = panel }, end.Token);
                while (await wire.ReadAsync(end.Token) is not null) { }
            }
            catch (Exception e) when (e is OperationCanceledException or WebSocketException or IOException) { }
        });
        WebPages.MapIcons(app);
        WebPages.MapFiles(app, (path, _) => path == "" ? "index.html" : path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ? null : path);
        return app;
    }

    // The panel on a device

    async Task AcceptAsync(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "";
        if (_attempts.IsBlocked(address)) { context.Response.StatusCode = 429; return; }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var wire = new Wire(socket, address);
        var device = "";
        try
        {
            if (!await wire.IntroduceAsync(them => Check(address, them) is { } key ? (device = them.Id, key).key : null, context.RequestAborted)) return;
            await UseAsync(wire, device, context.RequestAborted);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException) { } // the device left
    }

    string? Check(string address, Introduction them)
    {
        var key = Pairing.IsWellFormed(them) ? _keys.KeyOf(them.Id) : null;
        if (key is not null && Pairing.Same(Pairing.Proof(key, them.PcNonce, them.DeviceNonce, them.Id), them.Proof)) return key;
        _attempts.Failed(address);
        return null;
    }

    async Task UseAsync(Wire wire, string device, CancellationToken cancel)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
        var outbox = Channel.CreateUnbounded<object>();
        void Wake() => outbox.Writer.TryWrite("state");
        var held = false;
        hands.Changed += Wake;
        hands.Need(true);
        try
        {
            var tasks = new[] { SendAsync(), ReceiveAsync() };
            await Task.WhenAny(tasks);
            await over.CancelAsync();
            await Task.WhenAll(tasks);
        }
        finally
        {
            hands.Changed -= Wake;
            if (held) hands.Send(new { T = "up" }); // a device that drops off the network must not leave the button down
            hands.Need(false);
        }

        async Task SendAsync()
        {
            object? sent = null;
            while (true)
            {
                while (outbox.Reader.TryRead(out var message)) if (message is not string) await wire.WriteAsync(message, over.Token);
                if (_keys.KeyOf(device) is null) return; // no longer allowed
                var desktop = hands.Desktop;
                var state = new
                {
                    T = "state",
                    Ready = desktop is not null,
                    // Until the helper runs, only the difference between locked and not locked is known.
                    Screen = Name(SecureScreen.Of(SecureScreen.WTSGetActiveConsoleSessionId(), desktop ?? "Default")),
                };
                if (!state.Equals(sent)) { sent = state; await wire.WriteAsync(state, over.Token); }
                using var pause = CancellationTokenSource.CreateLinkedTokenSource(over.Token);
                pause.CancelAfter(500);
                try { await outbox.Reader.WaitToReadAsync(pause.Token); }
                catch (OperationCanceledException) when (!over.IsCancellationRequested) { }
            }
        }

        async Task ReceiveAsync()
        {
            while (await wire.ReadAsync(over.Token) is { } m)
            {
                // Passed on in the few forms the helper knows, with nothing else of what the device sent.
                object? command = m.Text("t") switch
                {
                    "ping" => null,
                    "type" => new { T = "type", Back = m.Whole("back", 0, 5000), Text = m.Text("text") },
                    "key" => new { T = "key", O = m.Text("o") },
                    "click" => new { T = "click", O = m.Text("o") == "right" ? "right" : "left" },
                    "move" => new { T = "move", X = m.Distance("x"), Y = m.Distance("y") },
                    "wheel" => new { T = "wheel", X = m.Distance("x"), Y = m.Distance("y") },
                    "down" => new { T = "down" },
                    "up" => new { T = "up" },
                    _ => null,
                };
                if (m.Text("t") == "ping") outbox.Writer.TryWrite(new { T = "pong" });
                if (command is null) continue;
                held = m.Text("t") switch { "down" => true, "up" => false, _ => held };
                hands.Send(command);
            }
        }
    }

    public static string Name(PcScreen screen) => screen switch { PcScreen.SignIn => "signin", PcScreen.Approval => "approval", _ => "" };

    // The normal Offhand program, which has no special rights. It can ask for its port, learn which devices may sign
    // in, and take that away from a device. It cannot add one, or send any input.

    async Task ServeProgramsAsync(CancellationToken cancel)
    {
        var first = true;
        var open = new List<Task>();
        while (true)
        {
            var security = PipeLines.For((WellKnownSidType.InteractiveSid, PipeAccessRights.ReadWrite));
            var pipe = NamedPipeServerStreamAcl.Create(place.PipeName, PipeDirection.InOut, 10, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : 0), 0, 0, security);
            first = false;
            try { await pipe.WaitForConnectionAsync(cancel); }
            catch { await pipe.DisposeAsync(); throw; }
            open.RemoveAll(t => t.IsCompleted);
            open.Add(Task.Run(() => ServeAsync(pipe, cancel), CancellationToken.None));
        }
    }

    async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken cancel)
    {
        await using var _ = pipe;
        using var lines = new PipeLines(pipe);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        Interlocked.Increment(ref _programs);
        try
        {
            await SetPagesAsync(); // frees the port
            var tasks = new[] { TellAsync(), ListenAsync() };
            await Task.WhenAny(tasks);
            await over.CancelAsync();
            await Task.WhenAll(tasks);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException) { }
        finally
        {
            Interlocked.Decrement(ref _programs);
            if (!cancel.IsCancellationRequested)
                // Offhand needs a moment to let go of its port.
                try { for (var i = 0; i < 6 && _standIn is null && _programs == 0; i++) { await SetPagesAsync(true); await Task.Delay(400, cancel); } }
                catch (Exception e) when (e is IOException or OperationCanceledException) { }
        }

        async Task TellAsync()
        {
            var sent = "";
            while (true)
            {
                var status = new { T = "status", SignInPlace.Version, _keys.Port, Devices = _keys.Devices.Select(d => d.Id).ToArray(), Ready = _panel is not null };
                var text = System.Text.Json.JsonSerializer.Serialize(status);
                if (text != sent) { sent = text; await lines.WriteAsync(status, over.Token); }
                await Task.Delay(400, over.Token);
            }
        }

        async Task ListenAsync()
        {
            while (await lines.ReadAsync(over.Token) is { } m)
                if (m.Text("t") == "forget") _keys.Forget(m.Text("id"));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try { await Task.WhenAll(_loops); }
        catch (OperationCanceledException) { }
        if (_standInOver is { } over) await over.CancelAsync();
        foreach (var app in new[] { _standIn, _panel }) if (app is not null) await StopAsync(app);
        await hands.DisposeAsync();
    }
}
