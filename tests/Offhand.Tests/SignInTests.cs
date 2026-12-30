using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Offhand.Model;
using Offhand.Server;
using Offhand.SignIn;
using Offhand.Win;
using Xunit;

namespace Offhand.Tests;

/// <summary>The sign-in service as a whole, on this PC only, with a stand-in for the part that presses keys.</summary>
public sealed class SignInTests : IAsyncLifetime
{
    sealed class FakeHands : IHands
    {
        public List<string> Got { get; } = [];
        public int Users;
        public string? Desktop { get; set; } = "Default";
        public event Action? Changed;
        public void Need(bool on) => Interlocked.Add(ref Users, on ? 1 : -1);
        public void Send(object command) { lock (Got) Got.Add(JsonSerializer.Serialize(command, Json.Options)); }
        public void Show(string desktop) { Desktop = desktop; Changed?.Invoke(); }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public string All { get { lock (Got) return string.Join("\n", Got); } }
    }

    /// <summary>A phone with the panel open.</summary>
    sealed class Panel : IDisposable
    {
        readonly ClientWebSocket _socket = new();
        SecureChannel? _channel;

        public static async Task<(Panel? Panel, string Answer)> OpenAsync(int port, string id, string key, string? origin = null)
        {
            var panel = new Panel();
            panel._socket.Options.SetRequestHeader("Origin", origin ?? $"http://localhost:{port}");
            await panel._socket.ConnectAsync(new Uri($"ws://localhost:{port}/ws"), default);
            var hello = (await panel.ReadAsync())!.Value;
            var (theirs, mine) = (hello.Text("nonce"), Pairing.NewNonce());
            if (hello.Text("t") != "hello") return (panel, hello.Text("t"));
            var auth = JsonSerializer.SerializeToUtf8Bytes(new { t = "auth", id, nonce = mine, proof = Pairing.Proof(key, theirs, mine, id), pair = true });
            await panel._socket.SendAsync(auth, WebSocketMessageType.Text, true, default);
            panel._channel = new SecureChannel(key, theirs, mine, onPc: false);
            var answer = await panel.ReadAsync();
            return (panel, answer?.Text("t") ?? "closed");
        }

        public Task SendAsync(object message) => _socket.SendAsync(_channel!.Seal(JsonSerializer.SerializeToUtf8Bytes(message)), WebSocketMessageType.Binary, true, default);

        public async Task<JsonElement?> ReadAsync()
        {
            var buffer = new byte[20_000];
            using var limit = new CancellationTokenSource(5000);
            WebSocketReceiveResult part;
            try { part = await _socket.ReceiveAsync(buffer, limit.Token); }
            catch (WebSocketException) { return null; }
            if (part.MessageType == WebSocketMessageType.Close) return null;
            var bytes = buffer[..part.Count];
            if (part.MessageType == WebSocketMessageType.Binary) bytes = _channel!.Open(bytes)!;
            return JsonDocument.Parse(bytes).RootElement.Clone();
        }

        public async Task<bool> SeesAsync(string screen)
        {
            while (await ReadAsync() is { } m) if (m.Text("t") == "state" && m.Text("screen") == screen) return true;
            return false;
        }

        public void Dispose() => _socket.Dispose();
    }

    const string Phone = "phone12345";
    static readonly string Key = new('a', 64);

    readonly SignInPlace _place = new(Directory.CreateTempSubdirectory("offhand-signin-").FullName, false);
    readonly FakeHands _hands = new();
    readonly int _port = FreePort();
    readonly HttpClient _web = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.Zero });
    SignInHost _host = null!;
    int PanelPort => SignInPlace.PanelPort(_port);

    static int FreePort()
    {
        while (true)
        {
            using var a = new TcpListener(IPAddress.Loopback, 0);
            a.Start();
            var port = ((IPEndPoint)a.LocalEndpoint).Port;
            try { using var b = new TcpListener(IPAddress.Loopback, port - 1); b.Start(); return port; }
            catch (SocketException) { }
        }
    }

    public async Task InitializeAsync()
    {
        new SignInKeys(_place).Allow(new SignInDevice { Id = Phone, Name = "Phone", Key = Key }, _port);
        _host = new SignInHost(_place, _hands, true);
        _host.Start();
        Assert.True(await UntilAsync(async () => await StatusAsync(PanelPort) == 200 && await StatusAsync(_port) == 200));
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _web.Dispose();
        Directory.Delete(_place.Folder, true);
    }

    static async Task<bool> UntilAsync(Func<Task<bool>> done)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await done()) return true;
            await Task.Delay(80);
        }
        return false;
    }

    static Task<bool> UntilAsync(Func<bool> done) => UntilAsync(() => Task.FromResult(done()));

    async Task<int> StatusAsync(int port, string path = "/")
    {
        try { using var answer = await _web.GetAsync($"http://localhost:{port}{path}"); return (int)answer.StatusCode; }
        catch (HttpRequestException) { return 0; }
    }

    [Fact]
    public async Task Only_a_device_with_its_own_key_gets_in()
    {
        using var stranger = (await Panel.OpenAsync(PanelPort, "stranger99", Key)).Panel;
        var (wrong, answer) = await Panel.OpenAsync(PanelPort, Phone, new string('b', 64));
        using (wrong) Assert.Equal("denied", answer);
        Assert.Equal(0, _hands.Users);
        var (right, welcome) = await Panel.OpenAsync(PanelPort, Phone, Key);
        using (right) Assert.Equal("ok", welcome);
    }

    [Fact]
    public async Task Another_website_cannot_connect()
    {
        await Assert.ThrowsAsync<WebSocketException>(() => Panel.OpenAsync(PanelPort, Phone, Key, "http://evil.example"));
        await Assert.ThrowsAsync<WebSocketException>(() => Panel.OpenAsync(PanelPort, Phone, Key, $"http://localhost:{_port}")); // not even the deck page
    }

    [Fact]
    public async Task Ten_wrong_answers_stop_an_address()
    {
        for (var i = 0; i < 10; i++) (await Panel.OpenAsync(PanelPort, Phone, new string('b', 64))).Panel?.Dispose();
        await Assert.ThrowsAsync<WebSocketException>(() => Panel.OpenAsync(PanelPort, Phone, Key));
    }

    [Fact]
    public async Task Input_arrives_in_the_forms_the_helper_knows_and_nothing_else()
    {
        var panel = (await Panel.OpenAsync(PanelPort, Phone, Key)).Panel!;
        await panel.SendAsync(new { t = "type", id = "pc", back = 1, text = "Pä\"ss" });
        await panel.SendAsync(new { t = "key", id = "pc", o = "Enter" });
        await panel.SendAsync(new { t = "move", id = "pad", x = 1e9, y = -2.5 });
        await panel.SendAsync(new { t = "click", id = "pad", o = "middle", command = "calc" });
        await panel.SendAsync(new { t = "command", text = "calc" });
        await panel.SendAsync(new { t = "down", id = "pad" });
        Assert.True(await UntilAsync(() => _hands.Got.Count >= 5));
        Assert.Equal("""
            {"t":"type","back":1,"text":"Pä\"ss"}
            {"t":"key","o":"Enter"}
            {"t":"move","x":2000,"y":-2.5}
            {"t":"click","o":"left"}
            {"t":"down"}
            """.ReplaceLineEndings("\n"), _hands.All);
        panel.Dispose(); // the phone drops off the network with a finger down
        Assert.True(await UntilAsync(() => _hands.Users == 0));
        Assert.EndsWith("{\"t\":\"up\"}", _hands.All);
    }

    [Fact]
    public async Task The_panel_hears_which_screen_Windows_shows()
    {
        using var panel = (await Panel.OpenAsync(PanelPort, Phone, Key)).Panel!;
        // A locked PC would say "signin" for all of these, so this only checks the change where it can be seen.
        if (SecureScreen.IsSignIn(SecureScreen.WTSGetActiveConsoleSessionId())) return;
        Assert.True(await panel.SeesAsync(""));
        _hands.Show("Winlogon");
        Assert.True(await panel.SeesAsync("approval"));
        _hands.Show("Default");
        Assert.True(await panel.SeesAsync(""));
    }

    [Fact]
    public async Task Offhand_gets_its_port_back_and_can_only_take_rights_away()
    {
        Assert.Equal("standin", (await Panel.OpenAsync(_port, Phone, Key)).Answer);
        using var panel = (await Panel.OpenAsync(PanelPort, Phone, Key)).Panel!;
        using (var link = new SignInLink(_place))
        {
            await link.ReadyAsync();
            Assert.True(link.IsOn);
            Assert.Equal(PanelPort, link.PanelPort);
            using (var port = new TcpListener(IPAddress.Loopback, _port)) port.Start(); // free, so Offhand can use it
            Assert.True(link.MaySignIn(Phone));
            await link.ForgetAsync(Phone);
            Assert.False(link.MaySignIn(Phone));
            while (await panel.ReadAsync() is not null) { } // and the open panel is closed
            Assert.Equal("denied", (await Panel.OpenAsync(PanelPort, Phone, Key)).Answer);
        }
        Assert.True(await UntilAsync(async () => await StatusAsync(_port) == 200)); // Offhand closed: the service answers again
    }

    [Fact]
    public async Task A_program_on_the_PC_cannot_add_a_device()
    {
        using var pipe = new System.IO.Pipes.NamedPipeClientStream(".", _place.PipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
        await pipe.ConnectAsync(3000);
        using var lines = new PipeLines(pipe);
        await lines.WriteAsync(new { t = "allow", id = "intruder01", key = Key, device = new { id = "intruder01", key = Key } });
        await lines.WriteAsync(new { t = "type", text = "hello" });
        await Task.Delay(300);
        Assert.Equal([Phone], new SignInKeys(_place).Devices.Select(d => d.Id));
        Assert.Empty(_hands.Got);
        Assert.DoesNotContain(Key, (await lines.ReadAsync())!.Value.GetRawText());
    }

    [Fact]
    public async Task The_panel_can_only_be_shown_by_the_deck_page()
    {
        using var panel = await _web.GetAsync($"http://localhost:{PanelPort}/");
        Assert.Contains($"frame-ancestors http://localhost:{_port}", panel.Headers.GetValues("Content-Security-Policy").Single());
        using var deck = await _web.GetAsync($"http://localhost:{_port}/");
        Assert.Contains($"frame-src http://localhost:{PanelPort}; frame-ancestors 'none'", deck.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(404, await StatusAsync(PanelPort, "/editor.html"));
        Assert.Equal(404, await StatusAsync(PanelPort, "/api/start"));
        Assert.Equal(404, await StatusAsync(_port, "/editor.html"));
        Assert.Equal(404, await StatusAsync(_port, "/api/start"));
    }
}

public class SignInPartsTests
{
    [Theory]
    [InlineData("192.168.1.20", true), InlineData("10.1.2.3", true), InlineData("172.16.0.1", true), InlineData("172.32.0.1", false), InlineData("127.0.0.1", true)]
    [InlineData("8.8.8.8", false), InlineData("::1", true), InlineData("fe80::1", true), InlineData("fd12::1", true), InlineData("2001:db8::1", false), InlineData("::ffff:192.168.0.9", true), InlineData("::ffff:8.8.8.8", false)]
    public void Only_home_addresses_count_as_home(string address, bool home) => Assert.Equal(home, Network.IsHome(IPAddress.Parse(address)));

    [Fact]
    public void Characters_become_keys_of_the_layout_in_use()
    {
        var layout = Native.GetKeyboardLayout(0);
        foreach (var c in "abcXYZ019")
        {
            var keys = InputInjector.KeysFor(c, layout);
            if (keys is null) continue; // a layout without Latin letters
            Assert.Equal(char.IsUpper(c), keys.Contains(KeyChord.Shift));
        }
        Assert.Null(InputInjector.KeysFor('\u4e2d', layout)); // no key for it, so it goes out as a character
    }

    [Fact]
    public void The_pipe_lets_a_normal_program_in_but_not_make_another_one()
    {
        // The rights a user has on the pipe of the real service, which belongs to the system.
        var name = "offhand-test-" + Guid.NewGuid().ToString("N");
        var security = new System.IO.Pipes.PipeSecurity();
        security.AddAccessRule(new(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.InteractiveSid, null), System.IO.Pipes.PipeAccessRights.ReadWrite, System.Security.AccessControl.AccessControlType.Allow));
        using var server = System.IO.Pipes.NamedPipeServerStreamAcl.Create(name, System.IO.Pipes.PipeDirection.InOut, 3, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous, 0, 0, security);
        using var client = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
        client.Connect(2000);
        Assert.True(client.IsConnected);
        Assert.Throws<UnauthorizedAccessException>(() => new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut, 3));
    }

    [Fact]
    public void This_session_is_recognised()
    {
        var session = (uint)System.Diagnostics.Process.GetCurrentProcess().SessionId;
        Assert.Equal(PcScreen.Desktop, SecureScreen.IsSignIn(session) ? PcScreen.Desktop : SecureScreen.Of(session, "Default"));
        Assert.False(SecureScreen.IsSignIn(99_999)); // no such session: do not guess
    }
}
