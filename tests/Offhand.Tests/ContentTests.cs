using System.Text.Json;
using Offhand.Import;
using Offhand.Model;
using Offhand.Win;
using Xunit;

namespace Offhand.Tests;

/// <summary>Checks everything that ships in the box, so a typing mistake in a starter set is found here.</summary>
public class ContentTests
{
    static readonly HashSet<string> Icons = ReadIcons();

    static HashSet<string> ReadIcons()
    {
        using var stream = typeof(Templates).Assembly.GetManifestResourceStream("www/icons.json")!;
        using var json = JsonDocument.Parse(stream);
        return json.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
    }

    public static TheoryData<string> TemplateIds() => new(Templates.All.Select(t => t.Id));

    [Theory, MemberData(nameof(TemplateIds))]
    public void Starter_sets_have_valid_keys_and_icons(string id)
    {
        var template = Templates.Get(id)!;
        var screen = Templates.Expand(template);
        Assert.NotEmpty(screen.Pages);
        Assert.True(template.IsDefault || template.Apps.Count > 0 || !string.IsNullOrEmpty(template.Hint)); // without a program it needs a line that says what it is for
        foreach (var action in screen.AllActions().Where(a => a.Type == "keys"))
            Assert.True(KeyChord.TryParse(action.Keys, out _, out var error), $"{id}: {action.Keys}: {error}");
        var icons = screen.Pages.SelectMany(p => p.Buttons).OfType<DeckButton>().Select(b => b.Icon)
            .Concat(screen.DialPages.SelectMany(p => p.Dials).OfType<DeckDial>().Select(d => d.Icon)).Append(screen.Icon);
        foreach (var icon in icons.OfType<string>().Where(i => i.StartsWith("lucide:")))
            Assert.True(Icons.Contains(icon["lucide:".Length..]), $"{id}: no icon {icon}");
        var pages = screen.Pages.Select(p => p.Id).Concat(screen.DialPages.Select(p => p.Id)).ToHashSet();
        foreach (var nav in screen.AllActions().Where(a => a.Type == "nav" && a.Target is not null))
            Assert.Contains(nav.Target!, pages);
        foreach (var page in screen.Pages.Where(p => p.DialPageId is not null)) Assert.Contains(page.DialPageId!, pages);
        var ids = screen.Pages.SelectMany(p => p.Buttons).OfType<DeckButton>().Select(b => b.Id).Concat(screen.DialPages.SelectMany(p => p.Dials).OfType<DeckDial>().Select(d => d.Id)).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }
}
