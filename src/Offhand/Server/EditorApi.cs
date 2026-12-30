using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Offhand.Import;
using Offhand.Model;
using Offhand.Win;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using QRCoder;

namespace Offhand.Server;

/// <summary>
/// What the editor uses. It can define actions that run programs, so it only answers on this PC, and only to a
/// page that holds the key created when the app started. Other web pages open in a browser here cannot use it.
/// </summary>
static class EditorApi
{
    public static void Map(WebApplication app, AppServices s)
    {
        var api = app.MapGroup("/api").AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var key = http.Request.Headers["X-Offhand-Key"].FirstOrDefault() ?? http.Request.Query["k"].FirstOrDefault() ?? "";
            if (!WebHost.IsLocal(http) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(s.EditorKey)))
                return Results.StatusCode(403);
            http.Response.Headers.CacheControl = "no-store";
            try { return await next(context); }
            catch (Exception e) when (e is InvalidDataException or IOException or JsonException) { return Results.BadRequest(new { Error = e.Message }); }
        });

        api.MapGet("/start", () => new
        {
            Screens = s.Store.Screens,
            Settings = SettingsView(s),
            Templates = Templates.All.Select(t => new
            {
                t.Id, t.Name, t.Color, t.Icon, t.Apps, t.IsDefault, t.Hint,
                Buttons = t.Pages.SelectMany(p => p.Items).Concat(t.More).Select(Templates.Button).OfType<DeckButton>(),
                Dials = t.DialPages.SelectMany(p => p.Items).Select(Templates.Dial).OfType<DeckDial>(),
            }),
            Keys = KeyChord.KeyNames.Keys,
            Focus = s.Hub.FocusInfo(),
            Devices = Devices(s),
            About.Version,
            Website = new Uri(About.Website).Host,
            Repository = "github.com/" + About.Repository,
        });

        // Screens

        api.MapPut("/screens/{id}", (string id, DeckScreen screen) =>
        {
            screen.Id = id;
            return Results.Ok(s.Store.Save(screen));
        });
        api.MapPost("/screens", (DeckScreen screen) => Results.Ok(s.Store.Save(screen)));
        api.MapPost("/screens/template/{id}", (string id) => Templates.Get(id) is { } t ? Results.Ok(Templates.Expand(t)) : Results.NotFound());
        api.MapPost("/screens/{id}/duplicate", (string id) =>
        {
            if (s.Store.Get(id)?.Clone() is not { } copy) return Results.NotFound();
            copy.RegenerateIds();
            copy.Name += " copy";
            copy.IsDefault = false;
            return Results.Ok(s.Store.Save(copy));
        });
        api.MapDelete("/screens/{id}", (string id) => s.Store.Delete(id) ? Results.Ok() : Results.NotFound());
        api.MapPut("/order", (List<string> ids) => { s.Store.Update(x => x.ScreenOrder = ids); s.Hub.Refresh(); return Results.Ok(); });
        api.MapPost("/preview", (IdRequest r) => { s.Hub.Preview(r.Id); return Results.Ok(); });

        // Sharing

        api.MapPost("/screens/{id}/export", async (string id) =>
        {
            if (s.Store.Get(id) is not { } screen) return Results.NotFound();
            var name = string.Concat(screen.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            var path = await s.Dialogs.SaveAsync("Export screen", name + ShareFile.Extension, $"Offhand screen (*{ShareFile.Extension})|*{ShareFile.Extension}");
            if (path is null) return Results.Ok(new { Saved = false });
            await File.WriteAllTextAsync(path, ShareFile.Export(screen, s.Store.Images));
            return Results.Ok(new { Saved = true, Path = path });
        });
        api.MapGet("/screens/{id}/share", (string id) => s.Store.Get(id) is { } screen ? Results.Text(ShareFile.Export(screen, s.Store.Images), "application/json") : Results.NotFound());
        api.MapPost("/import", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body, Encoding.UTF8);
            var (screen, review) = ShareFile.Import(await reader.ReadToEndAsync(), s.Store.Images);
            return Results.Ok(new { Screen = screen, Review = review });
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(ShareFile.MaxBytes));

        // Programs and pictures

        api.MapGet("/apps", async () =>
        {
            var running = AppCatalog.Running();
            var installed = await s.Catalog.Installed;
            return new { Running = running, Installed = installed };
        });
        api.MapPost("/app-icon", (IdRequest r) => new { Icon = s.Catalog.IconOf(r.Id) });
        api.MapPost("/images", async (HttpRequest request) =>
        {
            using var data = new MemoryStream();
            await request.Body.CopyToAsync(data);
            return Results.Ok(new { Icon = s.Store.Images.Add(data.ToArray()) });
        });
        api.MapPost("/browse/{kind}", async (string kind) => new { Path = await s.Dialogs.OpenAsync(kind) });

        // Trying things out

        api.MapPost("/test", async (ActionDef action) =>
        {
            var client = new TestClient();
            await s.Runner.RunAsync(action, client, "test");
            return new { client.Message };
        });

        // Phones

        api.MapGet("/connect", async () =>
        {
            var addresses = s.LocalOnly ? ["localhost"] : Network.Addresses();
            var code = s.Store.Settings.PairCode;
            return new
            {
                Code = string.Join('-', code.Chunk(4).Select(c => new string(c))),
                Links = addresses.Select(a => new { Address = $"http://{a}:{s.Web.Port}", Qr = Qr($"http://{a}:{s.Web.Port}/#pair={s.Store.Settings.PairKey}") }),
                Firewall = (s.LocalOnly ? FirewallState.Open : await Network.FirewallAsync(s.Web.Port)).ToString(),
                s.LocalOnly,
                Devices = Devices(s),
                SignIn = SignInView(s),
            };
        });
        api.MapGet("/devices", () => Devices(s));
        api.MapPost("/connect/new-code", () => { s.Pairing.ResetCode(); return Results.Ok(); });
        api.MapPost("/connect/network-settings", () => { Win.Launcher.Open("ms-settings:network"); return Results.Ok(); });
        api.MapPost("/connect/firewall", async () => new { Done = await Network.OpenFirewallAsync(s.Web.Port) });
        api.MapDelete("/devices/{id}", async (string id) =>
        {
            if (!await s.SignIn.ForgetAsync(id)) s.Store.Update(x => x.ForgetSignIn = [.. x.ForgetSignIn.Append(id).Distinct()]);
            return s.Pairing.Forget(id) ? Results.Ok() : Results.NotFound();
        });
        api.MapPut("/devices/{id}", (string id, DeviceRequest r) => s.Pairing.Configure(id, r.Name, r.Show) ? Results.Ok() : Results.NotFound());
        api.MapPost("/deck-window", () => { s.ShowDeckWindow(); return Results.Ok(); });

        // Signing in to Windows from a device. Everything that adds a right goes through a Windows approval prompt.

        api.MapPost("/signin/{id}", async (string id) =>
        {
            if (s.Store.Update(x => x.Devices.FirstOrDefault(d => d.Id == id), false) is not { } device) return Results.NotFound();
            var problem = s.Hub.HasOldPage(id) ? $"{device.Name} still shows the page from before Offhand was updated. Close that page and open it again. Then switch this on."
                : await s.SignIn.AllowAsync(device, s.Web.Port, (port, key) => s.Hub.SendSignInKey(id, port, key));
            return Results.Ok(new { Problem = problem, SignIn = SignInView(s) });
        });
        api.MapDelete("/signin/{id}", async (string id) => { await s.SignIn.ForgetAsync(id); return SignInView(s); });
        api.MapPost("/signin/update", async () => new { Problem = await s.SignIn.SetupAsync(SignIn.SetupRequest.Update, s.Web.Port), SignIn = SignInView(s) });
        api.MapDelete("/signin", async () => new { Problem = await s.SignIn.SetupAsync(SignIn.SetupRequest.Remove, s.Web.Port), SignIn = SignInView(s) });

        api.MapPut("/settings", (SettingsRequest r) =>
        {
            s.Store.Update(x =>
            {
                x.FollowEditor = r.FollowEditor ?? x.FollowEditor;
                x.CheckUpdates = r.CheckUpdates ?? x.CheckUpdates;
                x.Theme = r.Theme ?? x.Theme;
                if (r.Port is >= 1025 and <= 65535) x.Port = r.Port.Value;
                return true;
            });
            return SettingsView(s);
        });
        api.MapGet("/settings", () => SettingsView(s));
        api.MapPost("/autostart", async (AutostartRequest r) =>
        {
            // Windows would start the normal one, with other screens.
            if (s.LocalOnly) return Results.BadRequest(new { Error = "A copy for testing does not start with Windows." });
            var problem = await App.Autostart.SetAsync(r.On, r.Admin, s.Web.Port);
            // The copy with administrator rights waits for this one to close.
            var restart = problem is null && r is { On: true, Admin: true } && !Environment.IsPrivilegedProcess;
            if (restart) _ = Task.Delay(1500).ContinueWith(_ => s.Quit());
            return Results.Ok(new { Problem = problem, Restart = restart, Settings = SettingsView(s) });
        });

        // About

        var about = new About();
        api.MapGet("/update", (bool? now) => about.CheckAsync(now == true));
        api.MapPost("/open/{name}", (string name) =>
        {
            if (About.Link(name, s.Web.Port) is not { } address) return Results.NotFound();
            Win.Launcher.Open(address);
            return Results.Ok();
        });

        // Live updates for the editor

        api.MapGet("/events", async (HttpContext context) =>
        {
            context.Response.ContentType = "text/event-stream";
            var queue = Channel.CreateBounded<string>(new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropOldest });
            void OnActivity(string name, object data) => queue.Writer.TryWrite($"event: {name}\ndata: {JsonSerializer.Serialize(data, Json.Options)}\n\n");
            void OnScreen(string id) => OnActivity("screens", new { Id = id });
            s.Hub.Activity += OnActivity;
            s.Store.ScreenChanged += OnScreen;
            try
            {
                OnActivity("focus", s.Hub.FocusInfo());
                OnActivity("devices", s.Hub.ConnectedIds());
                await foreach (var line in queue.Reader.ReadAllAsync(context.RequestAborted))
                {
                    await context.Response.WriteAsync(line, context.RequestAborted);
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                s.Hub.Activity -= OnActivity;
                s.Store.ScreenChanged -= OnScreen;
            }
        });
    }

    static object SettingsView(AppServices s) => new
    {
        s.Store.Settings.FollowEditor, s.Store.Settings.CheckUpdates, s.Store.Settings.Theme, s.Store.Settings.Port, ActivePort = s.Web.Port,
        Autostart = !s.LocalOnly && App.Autostart.IsOn, DataFolder = s.Store.Root, Admin = Environment.IsPrivilegedProcess,
        AdminStart = !s.LocalOnly && App.AdminStart.IsOn, AdminStartOld = !s.LocalOnly && App.AdminStart.IsOn && App.AdminStart.IsOld, CanAdminStart = App.AdminStart.IsPossible && !s.LocalOnly,
    };

    static object SignInView(AppServices s)
    {
        var here = s.Hub.RemoteIds();
        return new
        {
            Possible = !s.LocalOnly || Assets.DevFolder is not null, Installed = s.SignIn.IsInstalled, On = s.SignIn.IsOn,
            Old = s.SignIn.IsOn && (s.SignIn.Version < SignIn.SignInPlace.Version || s.SignIn.DeckPort != s.Web.Port),
            Devices = s.Store.Update(x => x.Devices.OrderBy(d => d.Name).Select(d => new { d.Id, d.Name, Allowed = s.SignIn.MaySignIn(d.Id), Here = here.Contains(d.Id) }).Where(d => d.Allowed || d.Here).ToList(), false),
            Autostart = App.Autostart.IsOn,
        };
    }

    static object Devices(AppServices s)
    {
        var connected = s.Hub.ConnectedIds();
        return s.Store.Update(x => x.Devices.OrderByDescending(d => d.LastSeen)
            .Select(d => new { d.Id, d.Name, d.Paired, d.LastSeen, d.Show, Connected = connected.Contains(d.Id) }).ToList(), false);
    }

    static string Qr(string text)
    {
        using var data = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.M);
        using var code = new SvgQRCode(data);
        return code.GetGraphic(4, "#101418", "#ffffff", true, SvgQRCode.SizingMode.ViewBoxAttribute);
    }

    sealed class TestClient : Actions.IDeckClient
    {
        public string? Message { get; private set; }
        public void Navigate(string op, string? target) => Message = "This changes the page on the phone.";
        public void Toast(string text, bool problem = false) => Message = text;
    }

    sealed record IdRequest(string? Id);
    sealed record DeviceRequest(string? Name, string? Show);
    sealed record SettingsRequest(bool? FollowEditor, string? Theme, int? Port, bool? CheckUpdates);
    sealed record AutostartRequest(bool On, bool Admin);
}
