using System.Net;
using Offhand.Model;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = ImageStore.MaxBytes;
            if (localOnly) k.ListenLocalhost(port); else k.ListenAnyIP(port);
        });
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.DefaultIgnoreCondition = Json.Options.DefaultIgnoreCondition;
            o.SerializerOptions.Encoder = Json.Options.Encoder;
            o.SerializerOptions.MaxDepth = Json.Options.MaxDepth;
        });
        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            if (!Network.IsOwnHost(context.Request.Host.Host)) { context.Response.StatusCode = 421; return; }
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers.XFrameOptions = "DENY";
            headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; connect-src 'self' ws: wss:; base-uri 'none'; form-action 'none'";
            try { await next(); }
            catch (Exception e) when (!context.RequestAborted.IsCancellationRequested)
            {
                Log.Write($"{context.Request.Method} {context.Request.Path}: {e}"); // without the query, which can hold the key
                throw;
            }
        });
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10), KeepAliveTimeout = TimeSpan.FromSeconds(12) });

        app.Map("/ws", async context =>
        {
            var origin = context.Request.Headers.Origin.ToString();
            var sameSite = Uri.TryCreate(origin, UriKind.Absolute, out var from) && from.Authority.Equals(context.Request.Host.Value, StringComparison.OrdinalIgnoreCase);
            if (!context.WebSockets.IsWebSocketRequest || !sameSite) { context.Response.StatusCode = 400; return; }
            await services.Hub.AcceptAsync(context);
        });

        app.MapGet("/icon/{name}.svg", (string name, HttpContext context) =>
        {
            if (Assets.IconSvg(name) is not { } svg) return Results.NotFound();
            context.Response.Headers.CacheControl = "public, max-age=604800";
            return Results.Text(svg, "image/svg+xml");
        });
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

        app.MapGet("/{**path}", (string? path, HttpContext context) =>
        {
            path = string.IsNullOrEmpty(path) ? "index.html" : path;
            if (path is "editor" or "editor/") path = "editor.html";
            if (path == "editor.html" && !IsLocal(context)) return Results.NotFound();
            if (Assets.Web(path) is not { } file) return Results.NotFound();
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers.ETag = file.Tag;
            if (context.Request.Headers.IfNoneMatch == file.Tag) return Results.StatusCode(304);
            return Results.Bytes(file.Data, Assets.ContentType(path));
        });
        return app;
    }

    public static bool IsLocal(HttpContext context) => context.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote);

    public async ValueTask DisposeAsync()
    {
        if (_app is null) return;
        using var limit = new CancellationTokenSource(1500);
        try { await _app.StopAsync(limit.Token); }
        catch (OperationCanceledException) { }
        await _app.DisposeAsync();
    }
}
