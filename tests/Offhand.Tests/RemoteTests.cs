using System.Text.Json;
using Offhand.Import;
using Offhand.Model;
using Offhand.Server;
using Offhand.Win;
using Xunit;

namespace Offhand.Tests;

/// <summary>The keyboard, the pickers the PC fills, and the screen with a button of its own.</summary>
public class RemoteTests
{
    sealed class FakeDevices : IPcDevices
    {
        public readonly List<string> Done = [];
        public string? Screen = "desk";
        public string Speakers = "speakers", Mic = "mic";
        public int TvSoundAfter;
        public bool Broken;

        public List<SoundDevice> Sounds(bool input)
        {
            if (Broken) throw new InvalidOperationException("broken");
            if (input) return [new("mic", "Microphone (USB)", Mic == "mic"), new("webcam", "Webcam", Mic == "webcam")];
            List<SoundDevice> list = [new("speakers", "Speakers", Speakers == "speakers"), new("phones", "Headphones", Speakers == "phones")];
            if (Screen != "desk" && TvSoundAfter-- <= 0) list.Add(new("tvsound", "TV (HDMI)", Speakers == "tvsound"));
            return list;
        }

        public void UseSound(string id)
        {
            Done.Add("sound " + id);
            if (id is "mic" or "webcam") Mic = id; else Speakers = id;
        }

        public List<DisplayInfo> Screens() => [new("desk", "Monitor", "DisplayPort", Screen is "desk" or null), new("tv", "Lounge TV", "HDMI", Screen is "tv" or null)];

        public void UseScreen(string? key) { Done.Add("screen " + (key ?? "all")); Screen = key; }
    }

    static (PcChoices Choices, FakeDevices Pc, TempStore Store) Make()
    {
        var (pc, store) = (new FakeDevices(), new TempStore());
        return (new PcChoices(pc, store.Store) { SoundWait = TimeSpan.Zero }, pc, store);
    }

    static string IdOf(PcList list, string label) => list.Items.Single(i => i.Label == label).Id;

    [Fact]
    public async Task Sound_devices_are_listed_and_chosen()
    {
        var (choices, pc, store) = Make();
        using var _ = store;
        var list = choices.Read("output");
        Assert.Equal(["Speakers", "Headphones"], list.Items.Select(i => i.Label));
        Assert.Equal(IdOf(list, "Speakers"), list.Pick);
        Assert.DoesNotContain(list.Items, i => i.Id is "speakers" or "phones"); // Windows' own names stay on the PC

        Assert.Null(await choices.UseAsync("output", IdOf(list, "Headphones")));
        Assert.Equal(["sound phones"], pc.Done);
        Assert.Equal(IdOf(list, "Headphones"), choices.Read("output").Pick);

        Assert.Null(await choices.UseAsync("input", IdOf(choices.Read("input"), "Webcam")));
        Assert.Equal("webcam", pc.Mic);
    }

    [Fact]
    public async Task Only_what_is_on_the_list_can_be_chosen()
    {
        var (choices, pc, store) = Make();
        using var _ = store;
        foreach (var source in new[] { "output", "input", "display" })
            foreach (var choice in new[] { "", "nonsense", "speakers", "desk" })
                Assert.NotNull(await choices.UseAsync(source, choice));
        Assert.NotNull(await choices.UseAsync("input", IdOf(choices.Read("output"), "Headphones"))); // speakers are not a microphone
        Assert.Empty(pc.Done);
    }

    [Fact]
    public async Task Each_screen_remembers_its_sound()
    {
        var (choices, pc, store) = Make();
        using var _ = store;
        var screens = choices.Read("display");
        Assert.Equal(["Monitor", "Lounge TV", "Both screens"], screens.Items.Select(i => i.Label));
        Assert.Equal(IdOf(screens, "Monitor"), screens.Pick);

        await choices.UseAsync("output", IdOf(choices.Read("output"), "Headphones"));
        Assert.Null(await choices.UseAsync("display", IdOf(screens, "Lounge TV")));
        Assert.Equal("phones", pc.Speakers); // nothing chosen for the TV yet
        await choices.UseAsync("output", IdOf(choices.Read("output"), "TV (HDMI)"));

        await choices.UseAsync("display", IdOf(screens, "Monitor"));
        Assert.Equal("phones", pc.Speakers);

        pc.TvSoundAfter = 3; // the TV is slow
        await choices.UseAsync("display", IdOf(screens, "Lounge TV"));
        Assert.Equal("tvsound", pc.Speakers);

        await choices.UseAsync("display", "all");
        Assert.Equal("all", choices.Read("display").Pick);
        Assert.Equal("screen all", pc.Done.Last());
    }

    [Fact]
    public async Task A_problem_is_told_and_not_thrown()
    {
        var (choices, pc, store) = Make();
        using var _ = store;
        pc.Broken = true;
        Assert.Null(choices.Of("output")); // never waits for Windows
        Assert.Empty(choices.Read("output").Items);
        Assert.Equal("broken", await choices.UseAsync("output", "x"));
    }

    [Fact]
    public void This_pc_can_list_its_own_screens_and_sound()
    {
        // Only reads. Every PC that runs this has a different answer, and a build server may have none.
        foreach (var screen in Displays.List())
        {
            Assert.False(string.IsNullOrWhiteSpace(screen.Name));
            Assert.True(Displays.CanUseOnly(screen.Key), screen.Name); // only asks, nothing changes
        }
        using var audio = new AudioService();
        foreach (var sound in audio.Devices(false).Concat(audio.Devices(true))) Assert.False(string.IsNullOrWhiteSpace(sound.Name));
    }

    [Fact]
    public void A_picker_filled_by_the_pc_has_no_choices_of_its_own()
    {
        var b = new DeckButton { Kind = "picker", Source = "output", Options = [new() { Label = "Sneaky", Press = new ActionDef { Type = "command", Text = "calc" } }] };
        b.Normalize();
        Assert.Null(b.Options);
        b.Source = "registry";
        b.Normalize();
        Assert.Null(b.Source);
        var slider = new DeckButton { Kind = "slider", Source = "output" };
        slider.Normalize();
        Assert.Null(slider.Source);
    }

    [Fact]
    public void The_phone_learns_that_there_is_a_shortcut_but_not_which()
    {
        var screen = new DeckScreen
        {
            Pages = [new() { Slots = 2, Buttons = [new() { Kind = "type", Label = "Web address", Press = ActionDef.ForKeys("Ctrl+L") }, new() { Label = "Sleep", Confirm = true, Press = new ActionDef { Type = "system", Op = "sleep" } }] }],
        };
        screen.Normalize();
        var json = JsonSerializer.Serialize(ClientView.Of(screen), Json.Options);
        Assert.Contains("\"kind\":\"type\"", json);
        Assert.Contains("\"first\":true", json);
        Assert.Contains("\"confirm\":true", json);
        Assert.DoesNotContain("Ctrl+L", json);
    }

    [Fact]
    public void An_imported_keyboard_or_trackpad_is_pointed_out()
    {
        var screen = new DeckScreen { Pages = [new() { Name = "One", Buttons = [new() { Kind = "type", Label = "Write" }, new() { Kind = "pad" }, new() { Label = "Plain", Press = ActionDef.ForKeys("F13") }] }] };
        screen.Normalize();
        Assert.Equal(["Keyboard", "Mouse"], ShareFile.Review(screen).Select(r => r.Kind));
    }

    [Fact]
    public void The_remote_survives_export_import_and_a_restart()
    {
        using var mine = new TempStore();
        using var theirs = new TempStore();
        var screen = mine.Store.Save(Templates.Expand(Templates.Get("remote")!));
        var (copy, review) = ShareFile.Import(ShareFile.Export(screen, mine.Store.Images), theirs.Store.Images);
        theirs.Store.Save(copy);
        var kept = theirs.Reopen().Get(copy.Id)!;

        static string Shape(DeckScreen s) => s.Quick + "|" + string.Join(" ", s.Pages.Select(p => $"{p.Name}:{p.Slots}:{p.Columns}[" +
            string.Join(",", p.Buttons.Select(b => $"{b?.Kind}/{b?.Source}/{b?.Label}/{b?.Wide}x{b?.Tall}/{b?.Confirm}/{b?.Repeat}/{b?.Press?.Type}{b?.Press?.Op}{b?.Press?.Keys}{b?.Press?.Mode}")) + "]"));
        Assert.Equal(Shape(screen), Shape(kept));
        Assert.Contains(review, r => r.Kind == "Keyboard");
        Assert.Contains(review, r => r.Kind == "Mouse");
    }

    [Fact]
    public void The_remote_is_ready_made_but_not_added_by_itself()
    {
        var template = Templates.Get("remote")!;
        Assert.False(template.IsDefault);
        Assert.Empty(template.Apps);
        var screen = Templates.Expand(template);
        Assert.True(screen.Quick);
        var controls = screen.Pages.SelectMany(p => p.Buttons).OfType<DeckButton>().ToList();
        Assert.Contains(controls, b => b.Kind == "type");
        Assert.Contains(controls, b => b.Kind == "pad");
        Assert.Equal(["display", "input", "output"], controls.Select(b => b.Source).OfType<string>().Order());
        Assert.True(controls.Single(b => b.Press?.Op == "sleep").Confirm);
        Assert.Contains(screen.Pages.Single(p => p.Name == "Power").Buttons, b => b?.Press?.Op == "sleep");
        foreach (var page in screen.Pages.Where(p => p.Dynamic is null)) Assert.DoesNotContain(null, page.Buttons); // nothing left empty
    }
}
