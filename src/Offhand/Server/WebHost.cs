using Offhand.Model;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Offhand.Server;

/// <summary>The web server: the deck page for phones, and the editor for this PC only.</summary>
public sealed class WebHost(AppServices services) : IAsyncDisposable
{
    WebApplication? _app;

    public int Port { get; private set; }

    public async Task StartAsync(int port, bool localOnly)
    {
        // If the port is taken, try the next few, so another program cannot stop the deck from working.
        for (var attempt = 0; ; attempt++)
        {
            var app = Build(port + attempt, localOnly);
            try
            {
                await app.StartAsync();
                (_app, Port) = (app, port + attempt);
                return;
            }
            catch (IOException e) when (attempt < 10)
            {
                Log.Write($"Port {port + attempt} is not free: {e.Message}");
                await app.DisposeAsync();
            }
        }
    }

    WebApplication Build(int port, bool localOnly)
    {
        // The frame is allowed even without the service: signing in can be switched on while a page is open.
        var app = WebPages.Build(port, localOnly, context => WebPages.AllowFrame(context, SignIn.SignInPlace.PanelPort(port)));
        WebPages.MapSocket(app, services.Hub.AcceptAsync);
        WebPages.MapIcons(app);
        app.MapGet("/img/{id}", (string id, HttpContext context) =>
        {
            // For the editor. Devices get pictures through their encrypted connection.
            if (!IsLocal(context) || services.Store.Images.Read(id) is not { } data) return Results.NotFound();
            // An SVG can hold scripts. Opened on its own it must not run them.
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.Bytes(data, ImageStore.ContentType(id));
        });
        EditorApi.Map(app, services);
        WebPages.MapFiles(app, (path, context) => path switch
        {
            "" => "index.html",
            "editor" or "editor/" or "editor.html" => IsLocal(context) ? "editor.html" : null,
            _ => path,
        });
        return app;
    }

    public static bool IsLocal(HttpContext context) => WebPages.IsLocal(context);

    public async ValueTask DisposeAsync()
    {
        if (_app is null) return;
        using var limit = new CancellationTokenSource(1500);
        try { await _app.StopAsync(limit.Token); }
        catch (OperationCanceledException) { }
        await _app.DisposeAsync();
    }
}
