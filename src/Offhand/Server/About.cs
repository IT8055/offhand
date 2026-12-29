using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Offhand.Server;

public sealed record UpdateInfo(string Current, string? Latest, bool Newer, string? Problem);

/// <summary>Where Offhand comes from, and whether there is a newer version.</summary>
public sealed class About
{
    public const string Repository = "IT8055/offhand", Website = "https://walker-jones.eu";
    public static readonly string Version = typeof(About).Assembly.GetName().Version!.ToString(3);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8), DefaultRequestHeaders = { { "User-Agent", "Offhand" }, { "Accept", "application/vnd.github+json" } } };

    readonly SemaphoreSlim _gate = new(1, 1);
    (DateTime At, UpdateInfo Info)? _last;

    /// <summary>Pages the editor may open in the browser. It can name one of these, not an address of its own.</summary>
    public static string? Link(string name, int port) => name switch
    {
        "website" => Website,
        "repository" => $"https://github.com/{Repository}",
        "issues" => $"https://github.com/{Repository}/issues",
        "download" => $"https://github.com/{Repository}/releases/latest",
        "licenses" => $"http://localhost:{port}/licenses.txt",
        _ => null,
    };

    /// <summary>Asks GitHub for the newest version number. Sends nothing about this PC or its screens.</summary>
    public async Task<UpdateInfo> CheckAsync(bool now)
    {
        await _gate.WaitAsync();
        try
        {
            if (_last is { } last && DateTime.UtcNow - last.At < (now ? TimeSpan.FromSeconds(20) : TimeSpan.FromHours(12))) return last.Info;
            UpdateInfo info;
            try
            {
                using var response = await Http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
                response.EnsureSuccessStatusCode();
                var latest = (await response.Content.ReadFromJsonAsync<Release>())?.Tag?.TrimStart('v', 'V');
                info = new UpdateInfo(Version, latest, IsNewer(latest, Version), null);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
            {
                Log.Write("Version check: " + e.Message);
                return new UpdateInfo(Version, null, false, "Could not reach GitHub to look for a new version.");
            }
            _last = (DateTime.UtcNow, info);
            return info;
        }
        finally { _gate.Release(); }
    }

    public static bool IsNewer(string? latest, string current) =>
        System.Version.TryParse(latest, out var a) && System.Version.TryParse(current, out var b) && Full(a) > Full(b);

    static Version Full(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    sealed record Release([property: JsonPropertyName("tag_name")] string? Tag);
}
