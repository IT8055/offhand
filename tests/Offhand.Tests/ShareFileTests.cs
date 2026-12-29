using Offhand.Import;
using Offhand.Model;
using Xunit;

namespace Offhand.Tests;

public class ShareFileTests
{
    internal static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Fact]
    public void Carries_a_screen_and_its_pictures_to_another_pc()
    {
        using var mine = new TempStore();
        using var theirs = new TempStore();
        var icon = mine.Store.Images.Add(Png);
        var screen = mine.Add("Mine", ["a.exe"], s => { s.Devices = ["my-phone"]; s.IsDefault = true; s.Pages[0].Buttons[0]!.Icon = icon; });

        var (copy, review) = ShareFile.Import(ShareFile.Export(screen, mine.Store.Images), theirs.Store.Images);

        Assert.Equal("Mine", copy.Name);
        Assert.NotEqual(screen.Id, copy.Id);
        Assert.NotEqual(screen.Pages[0].Buttons[0]!.Id, copy.Pages[0].Buttons[0]!.Id);
        Assert.Empty(copy.Devices);
        Assert.False(copy.IsDefault);
        Assert.Empty(review);
        Assert.Equal(Png, theirs.Store.Images.Read(copy.Pages[0].Buttons[0]!.Icon!["img:".Length..]));
    }

    [Fact]
    public void Links_between_pages_still_work_after_import()
    {
        using var t = new TempStore();
        var screen = t.Add("Linked", [], s =>
        {
            var second = new ButtonPage { Name = "Second", Folder = true };
            s.Pages.Add(second);
            s.Pages[0].Buttons[0]!.Press = new ActionDef { Type = "nav", Op = "page", Target = second.Id };
        });
        var (copy, _) = ShareFile.Import(ShareFile.Export(screen, t.Store.Images), t.Store.Images);
        Assert.Equal(copy.Pages[1].Id, copy.Pages[0].Buttons[0]!.Press!.Target);
    }

    [Fact]
    public void Hides_the_user_folder_and_lists_what_can_run()
    {
        using var t = new TempStore();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var screen = t.Add("Risky", [], s => s.Pages[0].Buttons =
        [
            new DeckButton { Label = "Open", Press = new ActionDef { Type = "open", Target = Path.Combine(home, "notes.txt") } },
            new DeckButton { Label = "Hidden in a macro", Hold = new ActionDef { Type = "macro", Steps = [new() { Type = "command", Text = "del important" }] } },
            new DeckButton { Label = "Types", Fn = new FnLayer { Press = new ActionDef { Type = "text", Text = "format c:" } } },
        ]);
        var text = ShareFile.Export(screen, t.Store.Images);
        Assert.DoesNotContain(home.Replace("\\", "\\\\"), text, StringComparison.OrdinalIgnoreCase);
        var (_, review) = ShareFile.Import(text, t.Store.Images);
        Assert.Contains(review, r => r.What.Contains("notes.txt"));
        Assert.Contains(review, r => r.What.Contains("del important"));
        Assert.Contains(review, r => r.What.Contains("format c:"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"format\":\"something-else\",\"screen\":{}}")]
    public void Refuses_other_files(string text)
    {
        using var t = new TempStore();
        Assert.Throws<InvalidDataException>(() => ShareFile.Import(text, t.Store.Images));
    }

    [Fact]
    public void Pictures_must_be_pictures()
    {
        using var t = new TempStore();
        Assert.Throws<InvalidDataException>(() => t.Store.Images.Add("<html>hello</html>"u8.ToArray()));
        Assert.Null(t.Store.Images.Read(@"..\settings.json"));
    }
}
