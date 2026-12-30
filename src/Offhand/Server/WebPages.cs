using System.Net;
using Offhand.Model;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Offhand.Server;

/// <summary>What every web server in Offhand has in common: where it listens, who may ask, and the files it serves.</summary>
static class WebPages
{
    public static WebApplication Build(int port, bool localOnly, Func<HttpContext, string>? extraPolicy = null, Action<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerLimits>? limits = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = ImageStore.MaxBytes;
            limits?.Invoke(k.Limits);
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
            var extra = extraPolicy?.Invoke(context) ?? "frame-ancestors 'none'";
            if (extra.EndsWith("'none'")) headers.XFrameOptions = "DENY";
            headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; connect-src 'self' ws: wss:; base-uri 'none'; form-action 'none'; " + extra;
            try { await next(); }
            catch (Exception e) when (!context.RequestAborted.IsCancellationRequested)
            {
                Log.Write($"{context.Request.Method} {context.Request.Path}: {e}"); // without the query, which can hold the key
                throw;
            }
        });
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10), KeepAliveTimeout = TimeSpan.FromSeconds(12) });
        return app;
    }

    /// <summary>The policy of a page that shows the sign-in panel in a frame. The panel has a port of its own.</summary>
    public static string AllowFrame(HttpContext context, int panelPort) => $"frame-src http://{context.Request.Host.Host}:{panelPort}; frame-ancestors 'none'";

    public static void MapSocket(WebApplication app, Func<HttpContext, Task> accept) => app.Map("/ws", async context =>
    {
        // Only a page that came from this server may connect, not another website that is open on the device.
        var origin = context.Request.Headers.Origin.ToString();
        var sameSite = Uri.TryCreate(origin, UriKind.Absolute, out var from) && from.Authority.Equals(context.Request.Host.Value, StringComparison.OrdinalIgnoreCase);
        if (!context.WebSockets.IsWebSocketRequest || !sameSite) { context.Response.StatusCode = 400; return; }
        await accept(context);
    });

    public static void MapIcons(WebApplication app) => app.MapGet("/icon/{name}.svg", (string name, HttpContext context) =>
    {
        if (Assets.IconSvg(name) is not { } svg) return Results.NotFound();
        context.Response.Headers.CacheControl = "public, max-age=604800";
        return Results.Text(svg, "image/svg+xml");
    });

    /// <summary>Serves the web files. <paramref name="choose"/> turns the address into a file name, or null to refuse.</summary>
    public static void MapFiles(WebApplication app, Func<string, HttpContext, string?> choose) => app.MapGet("/{**path}", (string? path, HttpContext context) =>
    {
        path = choose(path ?? "", context);
        if (path is null || Assets.Web(path) is not { } file) return Results.NotFound();
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.ETag = file.Tag;
        if (context.Request.Headers.IfNoneMatch == file.Tag) return Results.StatusCode(304);
        return Results.Bytes(file.Data, Assets.ContentType(path));
    });

    public static bool IsLocal(HttpContext context) => context.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote);
}
