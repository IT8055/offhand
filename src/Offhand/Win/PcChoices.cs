using System.Security.Cryptography;
using System.Text;
using Offhand.Model;

namespace Offhand.Win;

/// <summary>What a picker can choose from when the PC fills it: the speakers, the microphone or the screens.</summary>
public interface IPcDevices
{
    List<SoundDevice> Sounds(bool input);
    void UseSound(string id);
    List<DisplayInfo> Screens();

    /// <summary>Uses one screen, or all of them when the key is null.</summary>
    void UseScreen(string? key);
}

public sealed class PcDevices(AudioService audio) : IPcDevices
{
    public List<SoundDevice> Sounds(bool input) => audio.Devices(input);
    public void UseSound(string id) => audio.UseDevice(id);
    public List<DisplayInfo> Screens() => Displays.List();
    public void UseScreen(string? key) { if (key is null) Displays.UseAll(); else Displays.UseOnly(key); }
}

public sealed record PcChoice(string Id, string Label, string? Detail, string Icon);

/// <summary>The choices right now. <see cref="Pick"/> is the one in use.</summary>
public sealed record PcList(IReadOnlyList<PcChoice> Items, string? Pick);

/// <summary>
/// Fills and carries out the pickers for sound and screens. Each combination of screens remembers its speakers,
/// so going to the TV also moves the sound there.
/// </summary>
public sealed class PcChoices(IPcDevices devices, Store store)
{
    const string AllScreens = "all";

    readonly object _gate = new();
    readonly SemaphoreSlim _changing = new(1, 1);
    readonly Dictionary<string, PcList> _lists = [];
    readonly Dictionary<string, long> _readAt = [];
    readonly HashSet<string> _reading = [];
    readonly object _oneRead = new(); // so that an older answer never replaces a newer one

    /// <summary>Raised when a list is new or different, so every device shows it at once.</summary>
    public event Action? Changed;

    /// <summary>TV speakers only exist once the TV picture is on, so they get some time to appear.</summary>
    internal TimeSpan SoundWait = TimeSpan.FromSeconds(1.5);

    /// <summary>Short names for devices, so that a phone does not get the long ones Windows uses.</summary>
    static string Short(string id) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..12];

    /// <summary>
    /// The list for "output", "input" or "display", or nothing when it was never read. It never waits: Windows can
    /// be slow to answer, so the list is read in the background, every few seconds while a device shows it.
    /// </summary>
    public PcList? Of(string source)
    {
        lock (_gate)
        {
            var due = !_readAt.TryGetValue(source, out var at) || Environment.TickCount64 - at > 2500;
            if (due && _reading.Add(source)) _ = Task.Run(() => Read(source));
            return _lists.GetValueOrDefault(source);
        }
    }

    /// <summary>Reads a list now.</summary>
    internal PcList Read(string source)
    {
        lock (_oneRead) return ReadNow(source);
    }

    PcList ReadNow(string source)
    {
        PcList? list = null;
        try { list = source == "display" ? Screens() : Sounds(source == "input"); }
        catch (Exception e) when (Expected(e)) { Log.Write($"Could not list {source}: {e.Message}"); }
        bool changed;
        lock (_gate)
        {
            var before = _lists.GetValueOrDefault(source);
            list ??= before ?? new PcList([], null);
            changed = before is null || before.Pick != list.Pick || !before.Items.SequenceEqual(list.Items);
            _lists[source] = list;
            _readAt[source] = Environment.TickCount64;
            _reading.Remove(source);
        }
        if (changed) Changed?.Invoke();
        return list;
    }

    static bool Expected(Exception e) => e is InvalidOperationException or System.Runtime.InteropServices.COMException or InvalidCastException;

    PcList Sounds(bool input)
    {
        var sounds = devices.Sounds(input);
        return new PcList(sounds.Select(s => new PcChoice(Short(s.Id), s.Name, null, input ? "lucide:mic" : IconOf(s.Name))).ToList(),
            sounds.FirstOrDefault(s => s.InUse) is { } now ? Short(now.Id) : null);
    }

    static string IconOf(string sound) =>
        sound.Contains("head", StringComparison.OrdinalIgnoreCase) || sound.Contains("buds", StringComparison.OrdinalIgnoreCase) ? "lucide:headphones"
        : sound.Contains("HDMI", StringComparison.OrdinalIgnoreCase) || sound.Contains("TV", StringComparison.Ordinal) ? "lucide:tv" : "lucide:volume-2";

    PcList Screens()
    {
        var screens = devices.Screens();
        var used = screens.Count(s => s.Active);
        var items = screens.Select(s => new PcChoice(Short(s.Key), s.Name, s.Detail, "lucide:monitor")).ToList();
        if (screens.Count > 1) items.Add(new PcChoice(AllScreens, screens.Count == 2 ? "Both screens" : "All screens", null, "lucide:monitor-smartphone"));
        return new PcList(items, used == 1 ? Short(screens.First(s => s.Active).Key) : used > 1 && used == screens.Count ? AllScreens : null);
    }

    /// <summary>Carries out a choice. Only something that is on the list right now can be chosen. Returns what went wrong, if anything.</summary>
    public async Task<string?> UseAsync(string source, string choice)
    {
        await _changing.WaitAsync();
        try
        {
            if (source == "display") await UseScreenAsync(choice); else UseSound(source == "input", choice);
            return null;
        }
        catch (Exception e) when (Expected(e))
        {
            Log.Write($"Could not change {source}: {e.Message}");
            return e is InvalidOperationException ? e.Message : "Windows did not change the sound device.";
        }
        finally
        {
            _changing.Release();
            Read(source);
        }
    }

    void UseSound(bool input, string choice)
    {
        var sound = devices.Sounds(input).FirstOrDefault(s => Short(s.Id) == choice) ?? throw new InvalidOperationException("That device is no longer connected.");
        devices.UseSound(sound.Id);
        if (input) return;
        var screens = ScreensInUse();
        store.Update(s => s.SoundForScreens[screens] = sound.Id);
    }

    async Task UseScreenAsync(string choice)
    {
        string? key = null;
        if (choice != AllScreens)
            key = devices.Screens().FirstOrDefault(s => Short(s.Key) == choice)?.Key ?? throw new InvalidOperationException("That screen is no longer connected.");
        devices.UseScreen(key);
        Read("display");
        var screens = ScreensInUse();
        if (store.Update(s => s.SoundForScreens.GetValueOrDefault(screens), false) is not { } wanted) return;
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(SoundWait);
            if (devices.Sounds(false).FirstOrDefault(s => s.Id == wanted) is not { } sound) continue;
            if (!sound.InUse) devices.UseSound(wanted);
            Read("output");
            return;
        }
    }

    string ScreensInUse() => Short(string.Join('|', devices.Screens().Where(s => s.Active).Select(s => s.Key).Order(StringComparer.Ordinal)));
}
