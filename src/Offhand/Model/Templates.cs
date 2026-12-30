using System.Text.Json;

namespace Offhand.Model;

/// <summary>
/// Ready-made shortcut sets, one JSON file per program. They fill the action library in the editor and can be
/// expanded into a complete screen. Buttons are written as ["Label", "icon", "Keys"], dials as
/// ["Label", "icon", "left keys", "right keys", "press keys"], or as objects for anything else.
/// </summary>
public sealed class Template
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#FF8F4A";
    public string Icon { get; set; } = "app-window";
    public List<string> Apps { get; set; } = [];
    public bool IsDefault { get; set; }
    public bool Quick { get; set; }

    /// <summary>One line for a set that is not for one program, shown when the user makes a new screen.</summary>
    public string? Hint { get; set; }
    public List<TemplatePage> Pages { get; set; } = [];
    public List<TemplatePage> DialPages { get; set; } = [];

    /// <summary>More buttons that appear in the library but not on the ready-made screen.</summary>
    public List<JsonElement> More { get; set; } = [];
}

public sealed class TemplatePage
{
    public string Name { get; set; } = "";
    public string? View { get; set; }
    public string? Dynamic { get; set; }
    public bool Folder { get; set; }
    public int? Slots { get; set; }
    public int? Columns { get; set; }

    /// <summary>Name of the dial page that belongs with this button page.</summary>
    public string? Dials { get; set; }
    public List<JsonElement> Items { get; set; } = [];
}

public static class Templates
{
    static readonly Lazy<List<Template>> Loaded = new(() => Server.Assets.Templates()
        .Select(json => JsonSerializer.Deserialize<Template>(json, Json.Options)!).OrderBy(t => t.IsDefault ? "" : t.Name).ToList());

    public static IReadOnlyList<Template> All => Loaded.Value;
    public static Template? Get(string? id) => All.FirstOrDefault(t => t.Id == id);

    public static DeckScreen Expand(Template t)
    {
        var screen = new DeckScreen
        {
            Name = t.Name, Color = t.Color, Icon = "lucide:" + t.Icon, Apps = [.. t.Apps], IsDefault = t.IsDefault, Quick = t.Quick,
            DialPages = t.DialPages.Select(p => new DialPage
            {
                Name = p.Name, View = p.View ?? "knobs", Dynamic = p.Dynamic, Dials = p.Items.Select(Dial).ToList(),
            }).ToList(),
        };
        screen.Pages = t.Pages.Select(p => new ButtonPage
        {
            Name = p.Name, Dynamic = p.Dynamic, Folder = p.Folder, Slots = p.Slots ?? Math.Max(12, p.Items.Count), Columns = p.Columns ?? 0,
            DialPageId = p.Dials is null ? null : screen.DialPages.FirstOrDefault(d => d.Name == p.Dials)?.Id,
            Buttons = p.Items.Select(Button).ToList(),
        }).ToList();

        // Templates link to pages by name. Screens link by id.
        foreach (var action in screen.AllActions().Where(a => a.Type == "nav" && a.Target is not null))
            action.Target = action.Op == "dials"
                ? screen.DialPages.FirstOrDefault(p => p.Name == action.Target)?.Id
                : screen.Pages.FirstOrDefault(p => p.Name == action.Target)?.Id ?? action.Target;
        screen.Normalize();
        return screen;
    }

    public static DeckButton? Button(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Null) return null;
        if (e.ValueKind == JsonValueKind.Array)
            return new DeckButton { Label = e[0].GetString(), Icon = "lucide:" + e[1].GetString(), Press = ActionDef.ForKeys(e[2].GetString()!) };
        var button = e.Deserialize<DeckButton>(Json.Options)!;
        button.Id = Ids.New();
        button.Icon = Prefix(button.Icon);
        return button;
    }

    public static DeckDial? Dial(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Null) return null;
        if (e.ValueKind == JsonValueKind.Array)
            return new DeckDial
            {
                Label = e[0].GetString(), Icon = "lucide:" + e[1].GetString(),
                Turn = ActionDef.Pair(ActionDef.ForKeys(e[2].GetString()!), ActionDef.ForKeys(e[3].GetString()!)),
                Press = e.GetArrayLength() > 4 ? ActionDef.ForKeys(e[4].GetString()!) : null,
            };
        var dial = e.Deserialize<DeckDial>(Json.Options)!;
        dial.Id = Ids.New();
        dial.Icon = Prefix(dial.Icon);
        return dial;
    }

    static string? Prefix(string? icon) => icon is null || icon.Contains(':') ? icon : "lucide:" + icon;
}
