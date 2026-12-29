using System.Text.Json;
using Offhand.Import;
using Offhand.Model;
using Offhand.Server;
using Xunit;

namespace Offhand.Tests;

/// <summary>Sliders, steppers, pickers, colours and trackpads, and the room they take.</summary>
public class ControlTests
{
    static DeckButton Plain(string label) => new() { Label = label, Press = ActionDef.ForKeys("F13") };
    static ActionDef Command(string text) => new() { Type = "command", Text = text };

    static DeckButton Picker() => new()
    {
        Kind = "picker",
        Label = "Mode",
        Options = [new() { Id = "a", Label = "Day", Press = Command("day.cmd") }, new() { Id = "b", Label = "Night", Press = Command("night.cmd") }],
    };

    [Fact]
    public void A_big_control_uses_up_empty_slots_and_keeps_every_button()
    {
        using var t = new TempStore();
        var page = t.Add("Big", [], s =>
        {
            s.Pages[0].Slots = 12;
            s.Pages[0].Buttons = [Plain("1"), new() { Kind = "pad", Wide = 3, Tall = 2 }, Plain("2"), .. new DeckButton?[9]];
        }).Pages[0];
        Assert.Equal(12, page.Slots);
        Assert.Equal(12, page.Buttons.Sum(b => b?.Slots ?? 1));
        Assert.Equal(["1", null, "2"], page.Buttons.Where(b => b is not null).Select(b => b!.Label));
    }

    [Fact]
    public void A_page_grows_rather_than_dropping_controls()
    {
        using var t = new TempStore();
        var page = t.Add("Full", [], s =>
        {
            s.Pages[0].Slots = 4;
            s.Pages[0].Buttons = [Plain("1"), Plain("2"), Plain("3"), new() { Kind = "slider", Wide = 4 }];
        }).Pages[0];
        Assert.Equal(7, page.Slots);
        Assert.Equal(4, page.Buttons.Count);
    }

    [Fact]
    public void Nonsense_in_a_file_is_put_right()
    {
        var b = new DeckButton { Kind = "rocket", Wide = 99, Tall = -3, Speed = double.NaN, Options = [new()] };
        b.Normalize();
        Assert.Null(b.Kind);
        Assert.Equal((4, null), (b.Wide, b.Tall));
        Assert.Null(b.Speed);
        Assert.Null(b.Options);

        var picker = new DeckButton { Kind = "picker", Options = [new() { Id = "same" }, new() { Id = "same" }, new() { Id = "" }, null!] };
        picker.Normalize();
        Assert.Equal(3, picker.Options!.Select(o => o.Id).Distinct().Count());
        Assert.All(picker.Options!, o => Assert.NotEqual("", o.Id));
    }

    [Theory]
    [InlineData(0, 100, 1, 0.5, "50")]
    [InlineData(0, 1, 0.1, 0.33, "0.3")]
    [InlineData(2700, 6500, 100, 1, "6500")]
    [InlineData(0, 10, 3, 1, "10")] // the end counts even when the steps do not land on it
    [InlineData(-5, 5, 0.5, 0, "-5")]
    [InlineData(10, 0, 1, 0, "0")] // the wrong way round
    [InlineData(5, 5, 0, 0, "5")]
    public void Positions_become_numbers(double min, double max, double step, double at, string text) =>
        Assert.Equal(text, ValueRange.Text(ValueRange.Of(new ActionDef { Min = min, Max = max, Step = step }).At(at)));

    [Fact]
    public void Numbers_are_written_the_same_in_every_language()
    {
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new("de-DE");
            Assert.Equal("1234.5", ValueRange.Text(1234.5));
        }
        finally { Thread.CurrentThread.CurrentCulture = before; }
    }

    [Fact]
    public void A_value_goes_into_the_action_and_leaves_the_original_alone()
    {
        var action = new ActionDef { Type = "macro", Steps = [Command("light --level {value}"), new() { Type = "open", Target = "https://lamp/{HEX}", Args = "{r},{g}" }] };
        var filled = action.Filled(("value", "40"), ("hex", "FF8800"), ("r", "255"), ("g", "136"));
        Assert.Equal("light --level 40", filled.Steps![0].Text);
        Assert.Equal(("https://lamp/FF8800", "255,136"), (filled.Steps[1].Target, filled.Steps[1].Args));
        Assert.Equal("light --level {value}", action.Steps![0].Text);
    }

    [Fact]
    public void A_shared_file_lists_what_choices_and_sliders_can_run_and_carries_their_pictures()
    {
        using var mine = new TempStore();
        using var theirs = new TempStore();
        var picker = Picker();
        picker.Options![0].Icon = mine.Store.Images.Add(ShareFileTests.Png);
        var slider = new DeckButton { Kind = "slider", Label = "Lamp", Turn = new() { Type = "value", A = Command("lamp {value}") } };
        var screen = mine.Add("Shared", [], s => s.Pages[0].Buttons = [picker, slider]);

        var (copy, review) = ShareFile.Import(ShareFile.Export(screen, mine.Store.Images), theirs.Store.Images);

        foreach (var text in new[] { "day.cmd", "night.cmd", "lamp {value}" }) Assert.Contains(review, r => r.What.Contains(text));
        var icon = copy.Pages[0].Buttons.OfType<DeckButton>().Single(b => b.Kind == "picker").Options![0].Icon!;
        Assert.Equal(ShareFileTests.Png, theirs.Store.Images.Read(icon["img:".Length..]));
    }

    [Fact]
    public void Devices_never_learn_what_a_control_does()
    {
        using var t = new TempStore();
        var screen = t.Add("Secret", [], s => s.Pages[0].Buttons =
        [
            Picker(),
            new() { Kind = "slider", Turn = new() { Type = "value", Min = 10, Max = 30, Step = 5, Unit = " K", A = Command("secret-lamp") } },
            new() { Kind = "color", Press = Command("secret-paint") },
        ]);
        var sent = JsonSerializer.Serialize(ClientView.Of(screen), Json.Options);
        foreach (var hidden in new[] { "day.cmd", "secret-lamp", "secret-paint" }) Assert.DoesNotContain(hidden, sent);
        Assert.Contains("Night", sent);
        Assert.Contains("\"range\":{\"min\":10,\"max\":30,\"step\":5}", sent);
        Assert.Contains("\"onRelease\":true", sent);
    }
}
