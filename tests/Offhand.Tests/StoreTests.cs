using Offhand.Model;
using Xunit;

namespace Offhand.Tests;

public class StoreTests
{
    [Fact]
    public void Picks_the_screen_for_the_program_in_front()
    {
        using var t = new TempStore();
        var other = t.Add("Everything", [], s => s.IsDefault = true);
        var editor = t.Add("Editor", ["Code"]);
        Assert.Equal(editor.Id, t.Store.Match("code.exe", "file.cs")?.Id);
        Assert.Equal(editor.Id, t.Store.Match("CODE.EXE", "file.cs")?.Id);
        Assert.Equal(other.Id, t.Store.Match("unknown.exe", "")?.Id);
        Assert.Equal(other.Id, t.Store.Match(null, null)?.Id);
    }

    [Fact]
    public void A_window_title_wins_over_the_program_alone()
    {
        using var t = new TempStore();
        var browser = t.Add("Browser", ["chrome.exe"]);
        var video = t.Add("YouTube", ["chrome.exe"], s => s.TitleContains = "youtube");
        Assert.Equal(video.Id, t.Store.Match("chrome.exe", "Song - YouTube - Google Chrome")?.Id);
        Assert.Equal(browser.Id, t.Store.Match("chrome.exe", "News")?.Id);
    }

    [Fact]
    public void Two_devices_can_show_different_screens_for_one_program()
    {
        using var t = new TempStore();
        var all = t.Add("For all", ["blender.exe"]);
        var tablet = t.Add("For the tablet", ["blender.exe"], s => s.Devices = ["tablet"]);
        Assert.Equal(tablet.Id, t.Store.Match("blender.exe", "", "tablet")?.Id);
        Assert.Equal(all.Id, t.Store.Match("blender.exe", "", "phone")?.Id);
    }

    [Fact]
    public void Switched_off_screens_are_not_used()
    {
        using var t = new TempStore();
        t.Add("Off", ["a.exe"], s => s.Enabled = false);
        Assert.Null(t.Store.Match("a.exe", ""));
        Assert.False(t.Reopen().Screens.Single().Enabled);
    }

    [Fact]
    public void Screens_survive_a_restart()
    {
        using var t = new TempStore();
        var saved = t.Add("Kept", ["a.exe"], s => s.Pages[0].Buttons[0]!.Press = new ActionDef { Type = "macro", Repeat = -1, Steps = [ActionDef.ForKeys("A"), new() { Type = "delay", Ms = 250 }] });
        var read = t.Reopen().Get(saved.Id)!;
        Assert.Equal(Json.Clone(saved).Pages[0].Buttons[0]!.Press!.Steps!.Count, read.Pages[0].Buttons[0]!.Press!.Steps!.Count);
        Assert.Equal(-1, read.Pages[0].Buttons[0]!.Press!.Repeat);
    }

    [Fact]
    public void Only_one_screen_is_the_fallback()
    {
        using var t = new TempStore();
        t.Add("First", [], s => s.IsDefault = true);
        var second = t.Add("Second", [], s => s.IsDefault = true);
        Assert.Equal(second.Id, Assert.Single(t.Store.Screens, s => s.IsDefault).Id);
    }

    [Fact]
    public async Task Saving_waits_for_another_program_that_has_the_file_open()
    {
        using var t = new TempStore();
        var screen = t.Add("Before", []);
        // The way a virus scanner holds a file: others may read it, but not replace it.
        var held = File.Open(Path.Combine(t.Store.ScreensDir, screen.Id + ".json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () => { await Task.Delay(150); held.Dispose(); });
        var changed = screen.Clone();
        changed.Name = "After";
        t.Store.Save(changed);
        await release;
        Assert.Equal("After", t.Reopen().Get(screen.Id)?.Name);
    }

    [Fact]
    public void A_file_that_stays_open_is_reported_and_keeps_its_old_content()
    {
        using var t = new TempStore();
        var screen = t.Add("Before", []);
        using (File.Open(Path.Combine(t.Store.ScreensDir, screen.Id + ".json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var changed = screen.Clone();
            changed.Name = "After";
            Assert.ThrowsAny<Exception>(() => t.Store.Save(changed));
        }
        Assert.Equal("Before", t.Reopen().Get(screen.Id)?.Name);
    }

    [Fact]
    public void Adding_one_picture_from_many_places_stores_it_once()
    {
        using var t = new TempStore();
        byte[] picture = [0x89, 0x50, 0x4E, 0x47, .. Enumerable.Repeat((byte)7, 200_000)];
        var ids = new string[16];
        Parallel.For(0, ids.Length, i =>
        {
            ids[i] = t.Store.Images.Add(picture);
            Assert.Equal(picture.Length, t.Store.Images.Read(ids[i][4..])?.Length);
        });
        Assert.Single(ids.Distinct());
        Assert.Single(Directory.GetFiles(Path.Combine(t.Store.Root, "images")));
    }
}
