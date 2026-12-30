using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Offhand.Actions;
using Offhand.Model;

namespace Offhand.Server;

/// <summary>One connected phone.</summary>
public sealed partial class DeckSession(DeckHub hub, WebSocket socket, string address) : IDeckClient, IAsyncDisposable
{
    sealed record Command(string Type, string Id, int Delta, double Value, bool Fn, string Choice = "", double X = 0, double Y = 0);

    readonly Channel<byte[]> _outbox = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest });
    readonly Channel<Command> _commands = Channel.CreateBounded<Command>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest });
    readonly Dictionary<string, ActionDef> _held = [];
    readonly SemaphoreSlim _wake = new(0, 1);
    readonly CancellationTokenSource _closed = new();
    readonly object _gate = new();

    readonly Dictionary<string, string> _sentValues = [];
    readonly Dictionary<string, string> _sentPages = [];
    DeckScreen? _screen;
    string? _visiting;
    string? _visitingFrom;
    bool _visitStays;
    readonly HashSet<string> _sentIcons = [];
    SecureChannel? _channel;
    string _sentFocus = "";
    string _sentScreens = "";

    public string DeviceId { get; private set; } = "";

    public async Task<bool> AuthenticateAsync(CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var nonce = Pairing.NewNonce();
        await WriteAsync(new { T = "hello", Nonce = nonce }, timeout.Token);
        if (await ReadAsync(timeout.Token) is not { } message || Text(message, "t") != "auth") return false;
        var theirs = Text(message, "nonce");
        var device = hub.Pairing.Authenticate(address, Text(message, "id"), Text(message, "name"), nonce, theirs, Text(message, "proof"), Flag(message, "pair"));
        if (device is null)
        {
            await WriteAsync(new { T = "denied" }, timeout.Token);
            await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "denied", timeout.Token);
            return false;
        }
        DeviceId = device.Id;
        // From here on nothing is readable on the network, in either direction. That the device can read this
        // answer also shows it that it reached the right PC.
        _channel = new SecureChannel(device.Key, nonce, theirs);
        await WriteAsync(new { T = "ok" }, timeout.Token);
        return true;
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, _closed.Token);
        var token = linked.Token;
        Sync();
        var tasks = new[] { SendLoop(token), CommandLoop(token), StateLoop(token), ReceiveLoop(token) };
        await Task.WhenAny(tasks);
        await linked.CancelAsync();
        try { await Task.WhenAll(tasks); }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or IOException) { }
    }

    public void Close(string reason)
    {
        Post(new { T = "bye", Reason = reason });
        _closed.CancelAfter(300);
    }

    // What this phone shows

    /// <summary>Works out the screen for this phone and sends whatever changed.</summary>
    public void Sync()
    {
        lock (_gate)
        {
            var app = hub.Tracker.Current;
            // A visit ends when another program gets focus, but not on a screen with a button of its own: with a
            // trackpad on it, the next click would take the trackpad away.
            if (_visiting is not null && !_visitStays && _visitingFrom != app.Exe) _visiting = null;
            var visited = hub.Store.Get(_visiting);
            if (visited is null) _visiting = null;
            var pinned = hub.FixedScreen(DeviceId);
            var screen = visited ?? hub.Store.Get(pinned) ?? hub.ScreenFor(DeviceId);

            var screens = JsonSerializer.Serialize(hub.Store.Screens.Where(s => s.Enabled)
                .Select(s => new { s.Id, s.Name, s.Icon, s.Color, Quick = s.Quick ? true : (bool?)null }), Json.Options);
            if (screens != _sentScreens)
            {
                _sentScreens = screens;
                Post(new { T = "screens", Items = JsonSerializer.Deserialize<JsonElement>(screens) });
            }
            var focus = new { T = "focus", Name = app.Path is null ? null : Win.AppCatalog.FriendlyName(app.Path), app.Title, Icon = hub.Catalog.IconOf(app.Path), Pinned = pinned, Quick = _visitStays ? _visiting : null };
            var focusText = JsonSerializer.Serialize(focus, Json.Options);
            if (focusText != _sentFocus) { _sentFocus = focusText; Post(focus); }

            if (!ReferenceEquals(screen, _screen))
            {
                _screen = screen;
                _sentValues.Clear();
                _sentPages.Clear();
                Post(new { T = "screen", Screen = screen is null ? null : ClientView.Of(screen) });
            }
        }
        WakeState();
    }

    public void WakeState()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { } // already awake
        catch (ObjectDisposedException) { }
    }

    public void Navigate(string op, string? target)
    {
        switch (op)
        {
            case "screen":
                lock (_gate)
                {
                    _visiting = target;
                    _visitingFrom = hub.Tracker.Current.Exe;
                    _visitStays = hub.Store.Get(target)?.Quick == true;
                }
                Sync();
                break;
            case "follow":
                _visiting = null;
                hub.Pairing.Configure(DeviceId, null, "");
                break;
            default:
                Post(new { T = "nav", Op = op, Target = target });
                break;
        }
    }

    public void Toast(string text, bool problem = false) => Post(new { T = "toast", Text = text, Problem = problem });

    // Live values

    async Task StateLoop(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            await _wake.WaitAsync(500, cancel);
            DeckScreen? screen;
            lock (_gate) screen = _screen;
            if (screen is null) continue;
            var pages = DynamicPages(screen);
            var values = Values(screen);
            lock (_gate)
            {
                if (!ReferenceEquals(screen, _screen)) continue;
                foreach (var (id, items) in pages)
                {
                    var text = JsonSerializer.Serialize(items, Json.Options);
                    if (_sentPages.GetValueOrDefault(id) == text) continue;
                    _sentPages[id] = text;
                    Post(new { T = "page", Id = id, Items = items });
                }
                var changed = new Dictionary<string, object>();
                foreach (var (id, value) in values)
                {
                    var text = JsonSerializer.Serialize(value, Json.Options);
                    if (_sentValues.GetValueOrDefault(id) == text) continue;
                    _sentValues[id] = text;
                    changed[id] = value;
                }
                if (changed.Count > 0) Post(new { T = "state", Values = changed });
            }
        }
    }

    Dictionary<string, object> DynamicPages(DeckScreen screen)
    {
        var pages = new Dictionary<string, object>();
        foreach (var page in screen.Pages.Where(p => p.Dynamic == "windows"))
            pages[page.Id] = hub.Windows().Take(40).Select(w => new { Id = "win:" + w.Handle, Label = w.Title, Icon = hub.Catalog.IconOf(w.Path), Style = "app" }).ToList();
        foreach (var page in screen.DialPages.Where(p => p.Dynamic == "mixer"))
            pages[page.Id] = hub.Mixer().Take(12).Select(a => new
            {
                Id = "mix:" + a.Key, Label = a.Name, Icon = hub.Catalog.IconOf(a.Path) ?? "lucide:bell", Level = true, Step = 0.02, Press = true,
            }).ToList();
        return pages;
    }

    Dictionary<string, object> Values(DeckScreen screen)
    {
        var values = new Dictionary<string, object>();
        var levels = new Dictionary<string, Win.Level?>();
        Win.Level? LevelOf(ActionDef action)
        {
            var key = action.Type + ":" + action.Target;
            return levels.TryGetValue(key, out var known) ? known : levels[key] = hub.Runner.LevelOf(action);
        }

        foreach (var b in screen.Pages.SelectMany(p => p.Buttons).OfType<DeckButton>())
        {
            if (b.Kind is not null)
            {
                object? shown = b switch
                {
                    { Kind: "slider" or "stepper", Turn: { Type: "volume" or "brightness" } level } => LevelValue(LevelOf(level)),
                    { Kind: "slider" or "stepper", Turn: { Type: "value" } own } when hub.Runner.ValueOf(own, b.Id) is var now =>
                        new { V = Math.Round(ValueRange.Of(own).Fraction(now), 4), S = ValueRange.Text(now) + own.Unit },
                    { Kind: "picker", Source: { } source } => hub.Choices.Of(source),
                    { Kind: "picker" or "color" } => new { Pick = hub.Runner.PickOf(b.Id) },
                    _ => null,
                };
                if (shown is not null) values[b.Id] = shown;
                continue;
            }
            object? value = b.Widget switch
            {
                "cpu" => new { V = Math.Round(hub.Stats.Cpu, 2), S = Percent(hub.Stats.Cpu) },
                "ram" => new { V = Math.Round(Win.SystemStats.Memory, 2), S = Percent(Win.SystemStats.Memory) },
                "battery" => new { V = Win.SystemStats.Battery ?? 1, S = Win.SystemStats.Battery is { } battery ? Percent(battery) : "Mains" },
                _ => null,
            };
            if (value is null)
                value = b.Press switch
                {
                    { Type: "volume", Op: "mute" } mute => LevelOf(mute) is { } l ? new { On = l.Muted } : null,
                    { Type: "toggle" } => new { On = hub.Runner.IsOn(b.Id) },
                    { Type: "macro" } => new { On = hub.Runner.IsRunning(b.Id) },
                    _ => null,
                };
            if (value is not null) values[b.Id] = value;
        }
        foreach (var d in screen.DialPages.SelectMany(p => p.Dials).OfType<DeckDial>())
            if (d.Turn is { Type: "volume" or "brightness" } turn)
                values[d.Id] = LevelValue(LevelOf(turn));
        if (screen.DialPages.Any(p => p.Dynamic == "mixer"))
            foreach (var a in hub.Mixer())
                values["mix:" + a.Key] = new { V = Math.Round(a.Level.Volume, 3), S = a.Level.Muted ? "Muted" : Percent(a.Level.Volume), Off = a.Level.Muted };
        if (screen.Pages.Any(p => p.Dynamic == "windows"))
            foreach (var w in hub.Windows())
                values["win:" + w.Handle] = new { On = w.Handle == hub.Tracker.Current.Window };
        return values;
    }

    static object LevelValue(Win.Level? level) => level is { } l
        ? new { V = Math.Round(l.Volume, 3), S = l.Muted ? "Muted" : Percent(l.Volume), Off = l.Muted }
        : new { V = 0.0, S = "", Off = true };

    static string Percent(double v) => Math.Round(v * 100) + "%";

    // Commands from the phone. A phone can only name a control. It cannot send actions of its own.

    async Task ReceiveLoop(CancellationToken cancel)
    {
        while (await ReadAsync(cancel) is { } message)
        {
            var type = Text(message, "t");
            var id = Text(message, "id");
            switch (type)
            {
                case "ping": Post(new { T = "pong" }); break;
                case "pin":
                    _visiting = null;
                    hub.Pairing.Configure(DeviceId, null, id);
                    break;
                case "visit": // the buttons at the top, for screens that have one
                    if (hub.Store.Get(id) is { Quick: true, Enabled: true }) Navigate("screen", id);
                    else { _visiting = null; Sync(); }
                    break;
                case "tap" or "long" or "down" or "up" or "turn" or "set" or "push":
                    var delta = Number(message, "d") is var d && double.IsFinite(d) ? (int)Math.Clamp(d, -60, 60) : 0;
                    await _commands.Writer.WriteAsync(new Command(type, id, delta, Number(message, "v"), Flag(message, "fn")), cancel);
                    break;
                case "pick" or "color" or "click" or "key":
                    await _commands.Writer.WriteAsync(new Command(type, id, 0, 0, false, Text(message, "o")), cancel);
                    break;
                case "type":
                    var back = Number(message, "back") is var n && double.IsFinite(n) ? (int)Math.Clamp(n, 0, 5000) : 0;
                    await _commands.Writer.WriteAsync(new Command(type, id, back, 0, false, Text(message, "text")), cancel);
                    break;
                case "move" or "wheel":
                    await _commands.Writer.WriteAsync(new Command(type, id, 0, 0, false, "", Distance(message, "x"), Distance(message, "y")), cancel);
                    break;
            }
        }
    }

    async Task CommandLoop(CancellationToken cancel)
    {
        Command? next = null;
        while (next is not null || await _commands.Reader.WaitToReadAsync(cancel))
        {
            var command = next;
            next = null;
            if (command is null && !_commands.Reader.TryRead(out command)) continue;
            // A fast spin can outrun the PC. Add waiting movement of the same dial together.
            while (command.Type is "turn" or "set" or "move" or "wheel" && _commands.Reader.TryRead(out next))
            {
                if (next.Type != command.Type || next.Id != command.Id || next.Fn != command.Fn) break;
                command = command.Type == "set" ? next
                    : command with { Delta = Math.Clamp(command.Delta + next.Delta, -60, 60), X = command.X + next.X, Y = command.Y + next.Y };
                next = null;
            }
            try { await Execute(command); }
            catch (Exception e) when (e is not OperationCanceledException) { Log.Write($"Command {command.Type}: {e}"); }
        }
    }

    async Task Execute(Command c)
    {
        if (c.Id.StartsWith("win:") && nint.TryParse(c.Id[4..], out var window))
        {
            if (hub.Windows().Any(w => w.Handle == window)) Win.ForegroundTracker.Activate(window);
            return;
        }
        if (c.Id.StartsWith("mix:"))
        {
            var volume = new ActionDef { Type = "volume", Target = c.Id[4..], Step = 2 };
            if (hub.Mixer().All(a => a.Key != volume.Target)) return;
            if (c.Type == "turn") await hub.Runner.TurnAsync(volume, 1, c.Delta, this, c.Id);
            else if (c.Type == "set") hub.Runner.SetLevel(volume, c.Value, this);
            else if (c.Type == "push") { volume.Op = "mute"; await hub.Runner.RunAsync(volume, this, c.Id); }
            hub.ForgetCachedLevels();
            WakeState();
            return;
        }
        if (hub.Store.FindControl(c.Id) is not { } control) return;

        if (control.Button is { Kind: not null } special) await Execute(special, c);
        else if (control.Button is { } button)
        {
            var press = c.Fn && button.Fn?.Press is { } alternative ? alternative : button.Press;
            switch (c.Type)
            {
                case "tap": hub.Pressed(c.Id); await hub.Runner.RunAsync(press, this, c.Id); break;
                case "long": hub.Pressed(c.Id); await hub.Runner.RunAsync(button.Hold, this, c.Id + "/hold"); break;
                case "down" when ActionRunner.IsHold(press) && !_held.ContainsKey(c.Id):
                    hub.Pressed(c.Id);
                    _held[c.Id] = press!;
                    hub.Runner.Press(press!, this);
                    break;
                case "up" when _held.Remove(c.Id, out var held): hub.Runner.Release(held); break;
            }
        }
        else if (control.Dial is { } dial)
        {
            var turn = c.Fn && dial.Fn?.Turn is { } fnTurn ? fnTurn : dial.Turn;
            hub.Pressed(c.Id);
            switch (c.Type)
            {
                case "turn": await hub.Runner.TurnAsync(turn, dial.Speed, c.Delta, this, c.Fn ? c.Id + "/fn" : c.Id); break;
                case "set": hub.Runner.SetLevel(turn, c.Value, this); break;
                case "push": await hub.Runner.RunAsync(c.Fn && dial.Fn?.Press is { } fnPress ? fnPress : dial.Press, this, c.Id + "/push"); break;
            }
        }
    }

    /// <summary>Sliders, pickers and the rest. Each takes only its own messages, so a button can never move the mouse.</summary>
    async Task Execute(DeckButton b, Command c)
    {
        switch (b.Kind, c.Type)
        {
            case ("slider", "set") when b.Turn is { } turn:
                hub.Pressed(b.Id);
                await hub.Runner.SlideAsync(turn, c.Value, this, b.Id);
                break;
            case ("slider" or "stepper", "turn") when b.Turn is { } turn:
                hub.Pressed(b.Id);
                await hub.Runner.TurnAsync(turn, b.Kind == "slider" ? b.Speed ?? 1 : 1, c.Delta, this, b.Id);
                break;
            case ("picker", "pick") when b.Source is { } source: hub.Pressed(b.Id); _ = ChooseAsync(source, c.Choice); break;
            case ("picker", "pick"): hub.Pressed(b.Id); await hub.Runner.PickAsync(b, c.Choice, this); break;
            case ("color", "color"): hub.Pressed(b.Id); await hub.Runner.ColorAsync(b, c.Choice, this); break;
            case ("type", "tap"): hub.Pressed(b.Id); await hub.Runner.RunAsync(b.Press, this, b.Id); break;
            case ("type", "type"): hub.Runner.Edit(c.Delta, c.Choice, this); break;
            case ("type", "key"): hub.Runner.Key(c.Choice, this); break;
            case ("pad", "move"): hub.Runner.MovePointer(c.X * (b.Speed ?? 1), c.Y * (b.Speed ?? 1), b.Id); break;
            case ("pad", "wheel"): hub.Runner.ScrollPointer(c.X, c.Y); break;
            case ("pad", "click"): hub.Pressed(b.Id); hub.Runner.ClickPointer(c.Choice == "right" ? "right" : "left"); break;
            case ("pad", "down") when _held.TryAdd(b.Id, new ActionDef { Type = "mouse", Op = "left" }): hub.Runner.GrabPointer(true); break;
            case ("pad", "up") when _held.Remove(b.Id, out var held): hub.Runner.Release(held); break;
        }
    }

    /// <summary>Changing the screen can take many seconds, so it does not hold up the other controls.</summary>
    async Task ChooseAsync(string source, string choice)
    {
        if (await hub.Choices.UseAsync(source, choice) is { } problem) Toast(problem, true);
    }

    // Transport

    void Post(object message)
    {
        var json = JsonSerializer.Serialize(message, Json.Options);
        lock (_sentIcons)
        {
            SendNewIcons(json);
            _outbox.Writer.TryWrite(Encoding.UTF8.GetBytes(json));
        }
    }

    [GeneratedRegex("\"(lucide:[a-z0-9-]+|img:[a-z0-9]+\\.[a-z]+)\"")]
    private static partial Regex IconReference();

    /// <summary>
    /// Icons go through the encrypted connection too, just before the first message that uses them. Loading them
    /// as normal files would show anyone on the network which programs and controls are in use.
    /// </summary>
    void SendNewIcons(string json)
    {
        const int largeMessage = 200_000;
        var icons = new Dictionary<string, string>();
        var size = 0;
        void Flush()
        {
            if (icons.Count > 0) _outbox.Writer.TryWrite(JsonSerializer.SerializeToUtf8Bytes(new { T = "icons", Items = icons }, Json.Options));
            icons.Clear();
            size = 0;
        }
        foreach (Match match in IconReference().Matches(json))
        {
            var icon = match.Groups[1].Value;
            if (_sentIcons.Contains(icon) || hub.IconData(icon) is not { } data) continue;
            _sentIcons.Add(icon);
            icons[icon] = data;
            size += data.Length;
            if (size > largeMessage) Flush();
        }
        Flush();
    }

    async Task SendLoop(CancellationToken cancel)
    {
        await foreach (var bytes in _outbox.Reader.ReadAllAsync(cancel)) await WriteAsync(bytes, cancel);
    }

    Task WriteAsync(object message, CancellationToken cancel) => WriteAsync(JsonSerializer.SerializeToUtf8Bytes(message, Json.Options), cancel);

    Task WriteAsync(byte[] json, CancellationToken cancel) => _channel is { } channel
        ? socket.SendAsync(channel.Seal(json), WebSocketMessageType.Binary, true, cancel)
        : socket.SendAsync(json, WebSocketMessageType.Text, true, cancel);

    async Task<JsonElement?> ReadAsync(CancellationToken cancel)
    {
        const int limit = 16 * 1024;
        var buffer = ArrayPool<byte>.Shared.Rent(limit);
        try
        {
            while (true)
            {
                var length = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    if (length >= limit) return null;
                    part = await socket.ReceiveAsync(buffer.AsMemory(length, limit - length), cancel);
                    if (part.MessageType == WebSocketMessageType.Close) return null;
                    length += part.Count;
                } while (!part.EndOfMessage);
                var json = buffer.AsMemory(0, length);
                if (_channel is not null)
                {
                    // Anything that is not encrypted, or was changed or repeated on the way, ends the connection.
                    if (part.MessageType != WebSocketMessageType.Binary || _channel.Open(json.Span) is not { } opened)
                    {
                        Log.Write($"Closed a connection from {address}: a message was not genuine.");
                        return null;
                    }
                    json = opened;
                }
                try
                {
                    using var document = JsonDocument.Parse(json);
                    if (document.RootElement.ValueKind == JsonValueKind.Object) return document.RootElement.Clone();
                }
                catch (JsonException) { } // ignore anything that is not a message
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    static string Text(JsonElement? m, string name) => m!.Value.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    static bool Flag(JsonElement m, string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    static double Number(JsonElement m, string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    static double Distance(JsonElement m, string name) => Number(m, name) is var v && double.IsFinite(v) ? Math.Clamp(v, -2000, 2000) : 0;

    public ValueTask DisposeAsync()
    {
        // A phone that drops off the network must not leave a key held down.
        foreach (var action in _held.Values) hub.Runner.Release(action);
        _held.Clear();
        _outbox.Writer.TryComplete();
        _closed.Dispose();
        _wake.Dispose();
        _channel?.Dispose();
        return ValueTask.CompletedTask;
    }
}
