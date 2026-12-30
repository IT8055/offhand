using System.Collections.Concurrent;
using System.Net.WebSockets;
using Offhand.Actions;
using Offhand.Model;
using Offhand.Win;
using Microsoft.AspNetCore.Http;

namespace Offhand.Server;

/// <summary>All connected phones, and what they should be showing.</summary>
public sealed class DeckHub
{
    readonly ConcurrentDictionary<DeckSession, byte> _sessions = new();
    readonly object _cacheGate = new();
    (long At, List<OpenWindow> Items) _windows = (0, []);
    (long At, List<AudioApp> Items) _mixer = (0, []);
    string? _previewId;

    public Store Store { get; }
    public ForegroundTracker Tracker { get; }
    public ActionRunner Runner { get; }
    public AudioService Audio { get; }
    public AppCatalog Catalog { get; }
    public SystemStats Stats { get; } = new();
    public Pairing Pairing { get; }
    public PcChoices Choices { get; }
    public SignIn.SignInLink SignIn { get; }

    /// <summary>For the editor: something is worth showing live. Arguments are the event name and its data.</summary>
    public event Action<string, object>? Activity;

    public DeckHub(Store store, ForegroundTracker tracker, ActionRunner runner, AudioService audio, AppCatalog catalog, Pairing pairing, PcChoices choices, SignIn.SignInLink signIn)
    {
        (Store, Tracker, Runner, Audio, Catalog, Pairing, Choices, SignIn) = (store, tracker, runner, audio, catalog, pairing, choices, signIn);
        tracker.Changed += () => Task.Run(Refresh);
        store.ScreenChanged += _ => Refresh();
        runner.StateChanged += WakeAll;
        choices.Changed += WakeAll;
        signIn.Changed += () =>
        {
            foreach (var s in _sessions.Keys) s.Sync();
            _ = ForgetSignInsAsync();
        };
        pairing.DevicesChanged += () =>
        {
            foreach (var s in _sessions.Keys)
                if (Store.Update(x => x.Devices.All(d => d.Id != s.DeviceId), false)) s.Close("forgotten"); else s.Sync();
            Activity?.Invoke("devices", ConnectedIds());
        };
    }

    /// <summary>Tells the sign-in service about devices that were removed while it did not run.</summary>
    async Task ForgetSignInsAsync()
    {
        foreach (var id in SignIn.IsOn ? Store.Update(x => x.ForgetSignIn.ToList(), false) : [])
            if (await SignIn.ForgetAsync(id)) Store.Update(x => x.ForgetSignIn.Remove(id));
    }

    void WakeAll() { foreach (var s in _sessions.Keys) s.WakeState(); }

    /// <summary>The screen a device should show while it follows the program in front.</summary>
    public DeckScreen? ScreenFor(string deviceId)
    {
        if (Tracker.EditorInFront && Store.Settings.FollowEditor && Store.Get(_previewId) is { } preview) return preview;
        return Store.Match(Tracker.Current.Exe, Tracker.Current.Title, deviceId);
    }

    /// <summary>The screen a device was told to always show, if any.</summary>
    public string? FixedScreen(string deviceId) => Store.Update(s => s.Devices.FirstOrDefault(d => d.Id == deviceId)?.Show, false);

    /// <summary>The editor tells us which screen is open, so phones can show it while it is being edited.</summary>
    public void Preview(string? screenId)
    {
        _previewId = screenId;
        Refresh();
    }

    public void Refresh()
    {
        foreach (var session in _sessions.Keys) session.Sync();
        Activity?.Invoke("focus", FocusInfo());
    }

    public object FocusInfo() => new
    {
        Tracker.Current.Exe,
        Tracker.Current.Title,
        Tracker.Current.Path,
        Tracker.Current.Elevated,
        Name = Tracker.Current.Path is { } path ? AppCatalog.FriendlyName(path) : null,
        Icon = Catalog.IconOf(Tracker.Current.Path),
        ScreenId = Store.Match(Tracker.Current.Exe, Tracker.Current.Title)?.Id,
    };

    /// <summary>An icon as text for a device: SVG code, or a picture as "type;base64,data".</summary>
    public string? IconData(string icon)
    {
        if (icon.StartsWith("lucide:")) return Assets.IconSvg(icon["lucide:".Length..]);
        var id = icon["img:".Length..];
        return Store.Images.Read(id) is { } data ? $"{ImageStore.ContentType(id)};base64,{Convert.ToBase64String(data)}" : null;
    }

    /// <summary>Connected devices that are not this PC itself. A dashboard on this PC has no use for signing in.</summary>
    public string[] RemoteIds() => _sessions.Keys.Where(s => s.IsRemote).Select(s => s.DeviceId).Distinct().ToArray();

    /// <summary>Whether a device only shows a page from before Offhand was updated, which cannot do what is new.</summary>
    public bool HasOldPage(string deviceId) => _sessions.Keys.Where(s => s.DeviceId == deviceId).ToList() is { Count: > 0 } sessions && sessions.All(s => s.HasOldPage);

    /// <summary>Gives a device the key it can sign in with. Returns false when it is not connected.</summary>
    public bool SendSignInKey(string deviceId, int port, string key)
    {
        var sessions = _sessions.Keys.Where(s => s.DeviceId == deviceId).ToList();
        foreach (var s in sessions) s.SendSignInKey(port, key);
        return sessions.Count > 0;
    }

    public string[] ConnectedIds() => _sessions.Keys.Select(s => s.DeviceId).Distinct().ToArray();

    public void Pressed(string id) => Activity?.Invoke("press", new { Id = id });

    // Window and sound lists are shared by all phones and refreshed at most every 700 ms.

    public List<OpenWindow> Windows() => Cached(ref _windows, WindowList.All);
    public List<AudioApp> Mixer() => Cached(ref _mixer, Audio.Apps);

    List<T> Cached<T>(ref (long At, List<T> Items) cache, Func<List<T>> read)
    {
        lock (_cacheGate)
        {
            if (Environment.TickCount64 - cache.At > 700) cache = (Environment.TickCount64, read());
            return cache.Items;
        }
    }

    public void ForgetCachedLevels()
    {
        lock (_cacheGate) _mixer.At = 0;
    }

    public async Task AcceptAsync(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "";
        if (Pairing.IsBlocked(address)) { context.Response.StatusCode = 429; return; }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        await using var session = new DeckSession(this, socket, address);
        try
        {
            if (!await session.AuthenticateAsync(context.RequestAborted)) return;
            _sessions[session] = 0;
            Activity?.Invoke("devices", ConnectedIds());
            await session.RunAsync(context.RequestAborted);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException) { } // the phone left
        finally
        {
            _sessions.TryRemove(session, out _);
            Activity?.Invoke("devices", ConnectedIds());
        }
    }
}
