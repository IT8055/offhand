using System.Text.Json;
using System.Text.Json.Serialization;

namespace Offhand.Model;

/// <summary>
/// A screen is what the user creates, assigns to programs and shares. It holds pages of buttons and
/// pages of dials. When one of its programs gets focus, every phone that is following shows it.
/// </summary>
public sealed class DeckScreen
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "New screen";
    public string? Description { get; set; }
    public string? Author { get; set; }
    public string Color { get; set; } = "#FF8F4A";
    public string? Icon { get; set; }

    /// <summary>Executable names, for example "photoshop.exe".</summary>
    public List<string> Apps { get; set; } = [];

    /// <summary>Optional: only match when the window title contains this text.</summary>
    public string? TitleContains { get; set; }

    /// <summary>
    /// Devices this screen is for. Empty means all of them. With several devices connected, each can have
    /// its own screen for the same program.
    /// </summary>
    public List<string> Devices { get; set; } = [];

    /// <summary>The screen used when no other screen matches the focused program.</summary>
    public bool IsDefault { get; set; }

    public bool Enabled { get; set; } = true;
    public List<ButtonPage> Pages { get; set; } = [];
    public List<DialPage> DialPages { get; set; } = [];

    /// <summary>Makes sure a screen from disk, a share file or the editor is complete and has usable ids.</summary>
    public void Normalize()
    {
        Pages ??= [];
        DialPages ??= [];
        Devices ??= [];
        Apps = (Apps ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(NormalizeExe)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (string.IsNullOrWhiteSpace(Name)) Name = "Untitled screen";
        if (string.IsNullOrWhiteSpace(Id)) Id = Ids.New();
        if (Pages.Count == 0) Pages.Add(new ButtonPage { Name = "Page 1" });

        var seen = new HashSet<string>(StringComparer.Ordinal);
        string Unique(string? id) => !string.IsNullOrWhiteSpace(id) && seen.Add(id) ? id : Fresh();
        string Fresh() { var id = Ids.New(); seen.Add(id); return id; }

        foreach (var page in Pages)
        {
            page.Id = Unique(page.Id);
            page.Slots = Math.Clamp(page.Slots, 1, 60);
            page.Columns = Math.Clamp(page.Columns, 0, 12);
            page.Buttons = Fit(page.Buttons, page.Slots);
            foreach (var button in page.Buttons)
                if (button is not null) button.Id = Unique(button.Id);
        }
        foreach (var page in DialPages)
        {
            page.Id = Unique(page.Id);
            page.Dials = Fit(page.Dials, page.View == "wheel" ? 4 : 6);
            foreach (var dial in page.Dials)
                if (dial is not null)
                {
                    dial.Id = Unique(dial.Id);
                    dial.Speed = double.IsFinite(dial.Speed) ? Math.Clamp(dial.Speed, 0.1, 10) : 1;
                }
        }
    }

    public static string NormalizeExe(string app)
    {
        app = app.Trim().Trim('"');
        var slash = app.LastIndexOfAny(['\\', '/']);
        if (slash >= 0) app = app[(slash + 1)..];
        app = app.ToLowerInvariant();
        return app.EndsWith(".exe") || app == "desktop" ? app : app + ".exe";
    }

    static List<T?> Fit<T>(List<T?>? list, int size) where T : class
    {
        list ??= [];
        while (list.Count < size) list.Add(null);
        if (list.Count > size) list.RemoveRange(size, list.Count - size);
        return list;
    }

    public DeckScreen Clone() => Json.Clone(this);

    /// <summary>Gives every item a new id and keeps the links between pages intact.</summary>
    public void RegenerateIds()
    {
        var map = new Dictionary<string, string>();
        string Renew(string id) => map[id] = Ids.New();

        Id = Renew(Id);
        foreach (var page in Pages)
        {
            page.Id = Renew(page.Id);
            foreach (var b in page.Buttons) if (b is not null) b.Id = Renew(b.Id);
        }
        foreach (var page in DialPages)
        {
            page.Id = Renew(page.Id);
            foreach (var d in page.Dials) if (d is not null) d.Id = Renew(d.Id);
        }
        foreach (var page in Pages)
            if (page.DialPageId is { } link) page.DialPageId = map.GetValueOrDefault(link);
        foreach (var action in AllActions())
            if (action.Type == "nav" && action.Target is { } target && map.TryGetValue(target, out var renamed))
                action.Target = renamed;
    }

    /// <summary>Every action on the screen, including the steps inside macros.</summary>
    public IEnumerable<ActionDef> AllActions()
    {
        foreach (var b in Pages.SelectMany(p => p.Buttons).OfType<DeckButton>())
            foreach (var a in Walk(b.Press, b.Hold, b.Fn?.Press)) yield return a;
        foreach (var d in DialPages.SelectMany(p => p.Dials).OfType<DeckDial>())
            foreach (var a in Walk(d.Turn, d.Press, d.Fn?.Turn, d.Fn?.Press)) yield return a;

        static IEnumerable<ActionDef> Walk(params ActionDef?[] roots)
        {
            foreach (var root in roots)
            {
                if (root is null) continue;
                yield return root;
                foreach (var child in Walk([root.Left, root.Right, root.A, root.B, .. root.Steps ?? []]))
                    yield return child;
            }
        }
    }
}

public sealed class ButtonPage
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "Page";
    public int Slots { get; set; } = 12;

    /// <summary>0 lets the phone pick the number of columns that gives the largest buttons.</summary>
    public int Columns { get; set; }

    /// <summary>Folder pages are not in the swipe order. They open from a button and have a way back.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Folder { get; set; }

    /// <summary>Dial page to show when this page opens.</summary>
    public string? DialPageId { get; set; }

    /// <summary>"windows" fills the page with the open windows instead of fixed buttons.</summary>
    public string? Dynamic { get; set; }

    public List<DeckButton?> Buttons { get; set; } = [];
}

public sealed class DialPage
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "Dials";

    /// <summary>"knobs", "faders" or "wheel".</summary>
    public string View { get; set; } = "knobs";

    /// <summary>"mixer" fills the page with the programs that are playing sound.</summary>
    public string? Dynamic { get; set; }

    public List<DeckDial?> Dials { get; set; } = [];
}

public sealed class DeckButton
{
    public string Id { get; set; } = Ids.New();
    public string? Label { get; set; }
    public string? Icon { get; set; }
    public string? Color { get; set; }

    /// <summary>"glyph" (default), "solid" or "image".</summary>
    public string? Style { get; set; }

    /// <summary>Shows live information: clock, date, week, stopwatch, cpu, ram, battery.</summary>
    public string? Widget { get; set; }

    public ActionDef? Press { get; set; }
    public ActionDef? Hold { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Repeat { get; set; }
    public FnLayer? Fn { get; set; }

}

public sealed class DeckDial
{
    public string Id { get; set; } = Ids.New();
    public string? Label { get; set; }
    public string? Icon { get; set; }
    public string? Color { get; set; }
    public ActionDef? Turn { get; set; }
    public ActionDef? Press { get; set; }

    /// <summary>Steps per detent. 0.5 is finer, 2 is faster.</summary>
    public double Speed { get; set; } = 1;
    public FnLayer? Fn { get; set; }
}

/// <summary>What a control does while Fn is on.</summary>
public sealed class FnLayer
{
    public string? Label { get; set; }
    public string? Icon { get; set; }
    public ActionDef? Press { get; set; }
    public ActionDef? Turn { get; set; }
}

/// <summary>
/// One action. <see cref="Type"/> decides which of the other fields are used:
/// keys, text, mouse, open, command, focusApp, media, volume, brightness, scroll, system, nav,
/// delay, macro, toggle and pair (a dial with one action for each direction).
/// </summary>
public sealed class ActionDef
{
    public string Type { get; set; } = "";
    public string? Keys { get; set; }
    public string? Mode { get; set; }
    public string? Text { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Enter { get; set; }
    public string? Op { get; set; }
    public string? Mods { get; set; }
    public string? Target { get; set; }
    public string? Args { get; set; }
    public string? Cwd { get; set; }
    public string? Shell { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Visible { get; set; }
    public double? Step { get; set; }
    public double? Value { get; set; }
    public int? Ms { get; set; }
    public int? Repeat { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Invert { get; set; }
    public List<ActionDef>? Steps { get; set; }
    public ActionDef? Left { get; set; }
    public ActionDef? Right { get; set; }
    public ActionDef? A { get; set; }
    public ActionDef? B { get; set; }

    public static ActionDef ForKeys(string keys) => new() { Type = "keys", Keys = keys };
    public static ActionDef Pair(ActionDef? left, ActionDef? right) => new() { Type = "pair", Left = left, Right = right };
}

public static class Ids
{
    public static string New() => Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6));
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = Create(false);
    public static readonly JsonSerializerOptions Indented = Create(true);

    static JsonSerializerOptions Create(bool indented) => new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = indented,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 48,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;
}
