using System.Text.Json;

namespace Offhand.Model;

/// <summary>Loads and saves screens, settings and images. One JSON file per screen.</summary>
public sealed class Store
{
    readonly object _gate = new();
    readonly Dictionary<string, DeckScreen> _screens = [];
    readonly Dictionary<string, ControlRef> _controls = [];

    public string Root { get; }
    public string ScreensDir => Path.Combine(Root, "screens");
    public string DeletedDir => Path.Combine(Root, "deleted");
    public ImageStore Images { get; }
    public AppSettings Settings { get; }

    /// <summary>Raised after a screen is saved or deleted. The argument is the screen id.</summary>
    public event Action<string>? ScreenChanged;

    public Store(string root)
    {
        Root = root;
        Directory.CreateDirectory(ScreensDir);
        Images = new ImageStore(Path.Combine(root, "images"));
        Settings = ReadJson<AppSettings>(SettingsPath) ?? new AppSettings();
        if (string.IsNullOrEmpty(Settings.PairCode)) Settings.PairCode = Server.Pairing.NewCode();
        if (string.IsNullOrEmpty(Settings.PairKey)) Settings.PairKey = Server.Pairing.NewQrKey();

        foreach (var file in Directory.EnumerateFiles(ScreensDir, "*.json"))
        {
            if (ReadJson<DeckScreen>(file) is not { } screen) continue;
            screen.Normalize();
            _screens[screen.Id] = screen;
        }
        Reindex();
        SaveSettings();
    }

    string SettingsPath => Path.Combine(Root, "settings.json");
    string PathOf(string id) => Path.Combine(ScreensDir, SafeName(id) + ".json");
    static string SafeName(string id) => string.Concat(id.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));

    public IReadOnlyList<DeckScreen> Screens
    {
        get
        {
            lock (_gate)
            {
                var order = Settings.ScreenOrder;
                return _screens.Values
                    .OrderBy(s => order.IndexOf(s.Id) is var i && i < 0 ? int.MaxValue : i)
                    .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }
    }

    public DeckScreen? Get(string? id)
    {
        if (id is null) return null;
        lock (_gate) return _screens.GetValueOrDefault(id);
    }

    public ControlRef? FindControl(string id)
    {
        lock (_gate) return _controls.GetValueOrDefault(id);
    }

    public DeckScreen Save(DeckScreen screen)
    {
        screen.Normalize();
        List<string> alsoChanged = [];
        lock (_gate)
        {
            // Only one default screen at a time.
            if (screen.IsDefault)
                foreach (var other in _screens.Values.Where(s => s.IsDefault && s.Id != screen.Id).ToList())
                {
                    var copy = other.Clone();
                    copy.IsDefault = false;
                    _screens[copy.Id] = copy;
                    WriteJson(PathOf(copy.Id), copy);
                    alsoChanged.Add(copy.Id);
                }
            if (!Settings.ScreenOrder.Contains(screen.Id)) Settings.ScreenOrder.Add(screen.Id);
            _screens[screen.Id] = screen;
            WriteJson(PathOf(screen.Id), screen);
            Reindex();
        }
        SaveSettings();
        foreach (var id in alsoChanged) ScreenChanged?.Invoke(id);
        ScreenChanged?.Invoke(screen.Id);
        return screen;
    }

    /// <summary>Moves the file to the "deleted" folder so a mistake can be undone.</summary>
    public bool Delete(string id)
    {
        lock (_gate)
        {
            if (!_screens.Remove(id)) return false;
            Directory.CreateDirectory(DeletedDir);
            var path = PathOf(id);
            if (File.Exists(path)) Patiently.Do(() => File.Move(path, Path.Combine(DeletedDir, Path.GetFileName(path)), true));
            Settings.ScreenOrder.Remove(id);
            Reindex();
        }
        SaveSettings();
        ScreenChanged?.Invoke(id);
        return true;
    }

    /// <summary>
    /// Finds the screen for a focused program on one device. A screen made for that device beats one for all
    /// devices, and a match on the window title beats a match on the program alone.
    /// </summary>
    public DeckScreen? Match(string? exe, string? title, string? deviceId = null)
    {
        var screens = Screens.Where(s => s.Enabled && (s.Devices.Count == 0 || (deviceId is not null && s.Devices.Contains(deviceId))))
            .OrderByDescending(s => s.Devices.Count > 0).ToList();
        if (exe is not null)
        {
            var candidates = screens.Where(s => s.Apps.Contains(exe, StringComparer.OrdinalIgnoreCase)).ToList();
            var byTitle = candidates.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.TitleContains) &&
                title?.Contains(s.TitleContains.Trim(), StringComparison.CurrentCultureIgnoreCase) == true);
            if (byTitle is not null) return byTitle;
            if (candidates.FirstOrDefault(s => string.IsNullOrWhiteSpace(s.TitleContains)) is { } byExe) return byExe;
        }
        return screens.FirstOrDefault(s => s.IsDefault) ?? screens.FirstOrDefault(s => s.Apps.Count == 0) ?? screens.FirstOrDefault();
    }

    public void SaveSettings()
    {
        lock (_gate) WriteJson(SettingsPath, Settings);
    }

    /// <summary>Reads or changes settings under the lock, and saves them unless told not to.</summary>
    public T Update<T>(Func<AppSettings, T> change, bool save = true)
    {
        lock (_gate)
        {
            var result = change(Settings);
            if (save) WriteJson(SettingsPath, Settings);
            return result;
        }
    }

    void Reindex()
    {
        _controls.Clear();
        foreach (var screen in _screens.Values)
        {
            foreach (var b in screen.Pages.SelectMany(p => p.Buttons).OfType<DeckButton>())
                _controls[b.Id] = new ControlRef(screen, b, null);
            foreach (var d in screen.DialPages.SelectMany(p => p.Dials).OfType<DeckDial>())
                _controls[d.Id] = new ControlRef(screen, null, d);
        }
    }

    static T? ReadJson<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(Patiently.Do(() => File.ReadAllText(path)), Json.Options) : null;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            // Keep the unreadable file for inspection rather than overwriting it.
            Log.Write($"Could not read {path}: {e.Message}");
            try { File.Copy(path, path + ".unreadable", true); } catch (IOException) { }
            return null;
        }
    }

    static void WriteJson<T>(string path, T value)
    {
        var json = JsonSerializer.Serialize(value, Json.Indented);
        var temp = path + ".tmp";
        Patiently.Do(() => File.WriteAllText(temp, json));
        Patiently.Do(() => File.Move(temp, path, true));
    }
}

/// <summary>
/// Tries a file operation again for about a second. A virus scanner or a sync program often opens a file right
/// after it was written, and Windows refuses to replace it until they are done.
/// </summary>
static class Patiently
{
    public static void Do(Action work) => Do(() => { work(); return true; });

    public static T Do<T>(Func<T> work)
    {
        for (var wait = 10; ; wait *= 2)
        {
            try { return work(); }
            catch (Exception e) when (wait < 1000 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(wait); }
        }
    }
}

public sealed record ControlRef(DeckScreen Screen, DeckButton? Button, DeckDial? Dial);

/// <summary>Images are stored under the hash of their content, so sharing and duplicating never clash.</summary>
public sealed class ImageStore(string dir)
{
    public const int MaxBytes = 4 * 1024 * 1024;

    public string Add(byte[] data)
    {
        var type = Sniff(data) ?? throw new InvalidDataException("That file is not a PNG, JPEG, GIF, WebP or SVG image.");
        if (data.Length > MaxBytes) throw new InvalidDataException("That image is larger than 4 MB.");
        Directory.CreateDirectory(dir);
        var id = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data))[..32] + "." + type;
        var path = Path.Combine(dir, id);
        if (!File.Exists(path))
        {
            // Under its own name first, so that nobody reads half a picture.
            var temp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllBytes(temp, data);
            Patiently.Do(() => File.Move(temp, path, true));
        }
        return "img:" + id;
    }

    public byte[]? Read(string id)
    {
        if (!id.All(c => char.IsAsciiLetterOrDigit(c) || c == '.') || id.Contains("..")) return null;
        var path = Path.Combine(dir, id);
        return File.Exists(path) ? Patiently.Do(() => File.ReadAllBytes(path)) : null;
    }

    public static string ContentType(string id) => Path.GetExtension(id) switch
    {
        ".png" => "image/png", ".jpg" => "image/jpeg", ".gif" => "image/gif", ".webp" => "image/webp",
        ".svg" => "image/svg+xml", _ => "application/octet-stream",
    };

    static string? Sniff(ReadOnlySpan<byte> d)
    {
        if (d.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return "png";
        if (d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "jpg";
        if (d.StartsWith("GIF8"u8)) return "gif";
        if (d.Length > 12 && d.StartsWith("RIFF"u8) && d[8..12].SequenceEqual("WEBP"u8)) return "webp";
        var head = System.Text.Encoding.UTF8.GetString(d[..Math.Min(d.Length, 1024)]);
        return head.Contains("<svg", StringComparison.OrdinalIgnoreCase) ? "svg" : null;
    }
}
