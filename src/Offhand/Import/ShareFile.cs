using System.Text.Json;
using Offhand.Model;

namespace Offhand.Import;

public sealed record ReviewItem(string Kind, string Where, string What);

/// <summary>A screen in one file, with its pictures, that can be sent to someone else.</summary>
public sealed class ShareFile
{
    public const string Extension = ".offhand";
    const string FormatName = "offhand-screen";
    public const int MaxBytes = 40 * 1024 * 1024;

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = 1;
    public DeckScreen? Screen { get; set; }
    public Dictionary<string, string> Images { get; set; } = [];

    public static string Export(DeckScreen source, ImageStore images)
    {
        var screen = source.Clone();
        screen.Devices = []; // these only mean something on this PC
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var action in screen.AllActions())
        {
            // Paths in the user's own folder would not work on another PC, and would show their account name.
            action.Target = Portable(action.Target);
            action.Args = Portable(action.Args);
            action.Cwd = Portable(action.Cwd);
            if (action.Type == "command") action.Text = Portable(action.Text);
        }
        var file = new ShareFile { Screen = screen };
        foreach (var icon in Icons(screen).Distinct())
            if (icon.StartsWith("img:") && images.Read(icon[4..]) is { } bytes) file.Images[icon] = Convert.ToBase64String(bytes);
        return JsonSerializer.Serialize(file, Json.Indented);

        string? Portable(string? path) => path?.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads a shared file. The screen gets new ids, so importing twice makes two screens.</summary>
    public static (DeckScreen Screen, List<ReviewItem> Review) Import(string text, ImageStore images)
    {
        ShareFile? file;
        try { file = JsonSerializer.Deserialize<ShareFile>(text, Json.Options); }
        catch (JsonException) { file = null; }
        if (file?.Screen is null || file.Format != FormatName) throw new InvalidDataException("That is not an Offhand screen file.");
        if (file.Version > 1) throw new InvalidDataException("That screen was made with a newer version of Offhand.");

        var renamed = new Dictionary<string, string>();
        foreach (var (name, data) in file.Images)
        {
            var buffer = new byte[data.Length];
            if (Convert.TryFromBase64String(data, buffer, out var length)) renamed[name] = images.Add(buffer[..length]);
        }
        var screen = file.Screen;
        screen.IsDefault = false;
        screen.Devices = [];
        screen.Normalize();
        screen.RegenerateIds();
        string? Rename(string? icon) => icon is not null && icon.StartsWith("img:") ? renamed.GetValueOrDefault(icon) : icon;
        screen.Icon = Rename(screen.Icon);
        foreach (var b in screen.Pages.SelectMany(p => p.Buttons).OfType<DeckButton>())
        {
            b.Icon = Rename(b.Icon);
            if (b.Fn is not null) b.Fn.Icon = Rename(b.Fn.Icon);
            foreach (var o in b.Options ?? []) o.Icon = Rename(o.Icon);
        }
        foreach (var d in screen.DialPages.SelectMany(p => p.Dials).OfType<DeckDial>())
        {
            d.Icon = Rename(d.Icon);
            if (d.Fn is not null) d.Fn.Icon = Rename(d.Fn.Icon);
        }
        return (screen, Review(screen));
    }

    /// <summary>Lists everything in a screen that starts programs or types text, so the user can check it before keeping it.</summary>
    public static List<ReviewItem> Review(DeckScreen screen)
    {
        var items = new List<ReviewItem>();
        void Look(string where, params ActionDef?[] actions)
        {
            foreach (var a in actions)
            {
                if (a is null) continue;
                var (kind, what) = a.Type switch
                {
                    "command" => ("Runs a command", a.Text),
                    "open" => ("Opens", $"{a.Target} {a.Args}".Trim()),
                    "focusApp" when a.Cwd is not null => ("Opens", a.Cwd),
                    "text" => ("Types", a.Text),
                    _ => (null, null),
                };
                if (kind is not null && !string.IsNullOrWhiteSpace(what)) items.Add(new ReviewItem(kind, where, what));
                Look(where, [a.Left, a.Right, a.A, a.B, .. a.Steps ?? []]);
            }
        }
        foreach (var page in screen.Pages)
            foreach (var b in page.Buttons.OfType<DeckButton>())
            {
                Look($"{page.Name}: {b.Label ?? "button"}", b.Press, b.Hold, b.Fn?.Press, b.Turn);
                if (b.Kind == "type") items.Add(new ReviewItem("Keyboard", $"{page.Name}: {b.Label ?? "keyboard"}", "Types whatever is typed on your devices"));
                if (b.Kind == "pad") items.Add(new ReviewItem("Mouse", $"{page.Name}: {b.Label ?? "trackpad"}", "Moves and clicks the mouse from your devices"));
                foreach (var o in b.Options ?? []) Look($"{page.Name}: {b.Label ?? "picker"}, {o.Label ?? "choice"}", o.Press);
            }
        foreach (var page in screen.DialPages)
            foreach (var d in page.Dials.OfType<DeckDial>()) Look($"{page.Name}: {d.Label ?? "dial"}", d.Turn, d.Press, d.Fn?.Turn, d.Fn?.Press);
        return items;
    }

    static IEnumerable<string> Icons(DeckScreen s) =>
        new[] { s.Icon }
            .Concat(s.Pages.SelectMany(p => p.Buttons).OfType<DeckButton>().SelectMany(b => new[] { b.Icon, b.Fn?.Icon }.Concat(b.Options?.Select(o => o.Icon) ?? [])))
            .Concat(s.DialPages.SelectMany(p => p.Dials).OfType<DeckDial>().SelectMany(d => new[] { d.Icon, d.Fn?.Icon }))
            .OfType<string>();
}
