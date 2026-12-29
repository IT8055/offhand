using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Offhand.Server;

/// <summary>Web files and icons built into the program.</summary>
public static class Assets
{
    static readonly Assembly Self = typeof(Assets).Assembly;
    static readonly Dictionary<string, string> Resources = Self.GetManifestResourceNames().ToDictionary(n => n.Replace('\\', '/'), n => n, StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, (byte[] Data, string Tag)?> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly Lazy<Dictionary<string, string>> Icons = new(LoadIcons);

    /// <summary>Set while developing, to serve the web files from disk.</summary>
    public static string? DevFolder { get; set; }

    public static HashSet<string> IconNames => [.. Icons.Value.Keys];

    public static (byte[] Data, string Tag)? Web(string path)
    {
        if (DevFolder is { } dir)
        {
            var full = Path.GetFullPath(Path.Combine(dir, path));
            return full.StartsWith(Path.GetFullPath(dir)) && File.Exists(full) ? Tagged(File.ReadAllBytes(full)) : null;
        }
        return Cache.GetOrAdd(path, p => Read("www/" + p) is { } data ? Tagged(data) : null);
    }

    static (byte[], string)? Tagged(byte[] data) => (data, "\"" + Convert.ToHexStringLower(SHA256.HashData(data))[..16] + "\"");

    public static byte[]? Read(string name)
    {
        if (!Resources.TryGetValue(name, out var actual)) return null;
        using var stream = Self.GetManifestResourceStream(actual)!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public static IEnumerable<string> Templates() => Resources.Keys.Where(n => n.StartsWith("templates/")).Select(n => Encoding.UTF8.GetString(Read(n)!));

    /// <summary>One icon as an SVG file. The page uses it as a mask, so it takes any colour.</summary>
    public static string? IconSvg(string name) => Icons.Value.TryGetValue(name, out var inner)
        ? $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="#000" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round">{inner}</svg>"""
        : null;

    static Dictionary<string, string> LoadIcons()
    {
        var all = JsonSerializer.Deserialize<Dictionary<string, string[]>>(Read("www/icons.json") ?? "{}"u8.ToArray())!;
        return all.ToDictionary(i => i.Key, i => i.Value[0]);
    }

    public static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8",
        ".json" or ".webmanifest" => "application/json; charset=utf-8", ".svg" => "image/svg+xml", ".png" => "image/png",
        ".woff2" => "font/woff2", ".txt" => "text/plain; charset=utf-8", ".mp4" => "video/mp4", _ => "application/octet-stream",
    };
}
