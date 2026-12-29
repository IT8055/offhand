using System.Diagnostics;
using Offhand.Actions;
using Offhand.Model;
using Offhand.Server;
using Offhand.Win;

namespace Offhand.App;

/// <summary>The running program: a tray icon, the editor window and the server behind them.</summary>
public sealed class TrayApp : ApplicationContext
{
    readonly AppOptions _options;
    readonly SynchronizationContext _ui;
    readonly NotifyIcon _tray;
    readonly Icon _icon;
    readonly EventWaitHandle _showSignal;
    readonly RegisteredWaitHandle _showWait;
    readonly string _webViewFolder;
    AppServices? _services;
    readonly Dictionary<int, WebWindow> _decks = [];
    WebWindow? _editor;
    bool _quitting;

    public TrayApp(AppOptions options)
    {
        _options = options;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _icon = new Icon(new MemoryStream(Assets.Read("assets/app.ico")!), SystemInformation.SmallIconSize);
        _webViewFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Offhand", "WebView2", options.InstanceName);

        // Starting the program again opens the editor of the copy that is already running.
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, options.InstanceName + "-show");
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => _ui.Post(_ => ShowEditor(), null), null, -1, false);

        var menu = new ContextMenuStrip();
        _tray = new NotifyIcon { Icon = _icon, Text = "Offhand", Visible = true, ContextMenuStrip = menu };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowEditor(); };
        var autostart = new ToolStripMenuItem("Start with Windows", null, (_, _) => Autostart.Set(!Autostart.IsOn));
        menu.Items.Add(new ToolStripMenuItem("Open Offhand", null, (_, _) => ShowEditor()) { Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add("Connect a device", null, (_, _) => ShowEditor("connect"));
        menu.Items.Add("New dashboard on this PC", null, (_, _) => ShowDeck());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(autostart);
        if (!Environment.IsPrivilegedProcess) menu.Items.Add("Restart as administrator", null, (_, _) => RestartAsAdmin());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("About Offhand", null, (_, _) => ShowEditor("about"));
        menu.Items.Add("Quit", null, async (_, _) => await QuitAsync());
        menu.Opening += (_, _) => autostart.Checked = Autostart.IsOn;

        _ = StartAsync();
    }

    async Task StartAsync()
    {
        try
        {
            var store = new Store(_options.DataFolder);
            var tracker = new ForegroundTracker();
            var input = new InputInjector();
            // The sound interfaces belong to worker threads, so they are created on one.
            var audio = await Task.Run(() => new AudioService());
            var brightness = new BrightnessService();
            var catalog = new AppCatalog(store.Images);
            var runner = new ActionRunner(tracker, input, audio, brightness, OnUiThread);
            var pairing = new Pairing(store);
            _services = new AppServices
            {
                Store = store, Tracker = tracker, Input = input, Audio = audio, Brightness = brightness, Catalog = catalog,
                Runner = runner, Pairing = pairing, Hub = new DeckHub(store, tracker, runner, audio, catalog, pairing),
                Dialogs = new Dialogs(OnUiThread, () => _editor),
                ShowDeckWindow = () => _ui.Post(_ => ShowDeck(), null), LocalOnly = _options.LocalOnly,
            };
            pairing.NewDevice += d => _ui.Post(_ => _tray.ShowBalloonTip(4000, "Device connected", $"{d.Name} can now control this PC. You can remove it in Offhand at any time.", ToolTipIcon.Info), null);

            var firstRun = !store.Settings.FirstRunDone;
            if (firstRun) await CreateStarterScreensAsync(store, catalog);
            await _services.Web.StartAsync(_options.Port ?? store.Settings.Port, _options.LocalOnly);
            Log.Write($"Listening on port {_services.Web.Port}{(_options.LocalOnly ? " (this PC only)" : "")}");
            _tray.Text = $"Offhand (port {_services.Web.Port})";
            // Development only: lets tests open the editor in their own browser.
            if (_options.WebFolder is not null) File.WriteAllText(Path.Combine(_options.DataFolder, "editor-url.txt"), _services.EditorUrl);
            if (!_options.Minimized) ShowEditor(firstRun ? "welcome" : null);
        }
        catch (Exception e)
        {
            Log.Write("Start failed: " + e);
            MessageBox.Show($"Offhand could not start.\n\n{e.Message}\n\nDetails are in {Path.Combine(_options.DataFolder, "log.txt")}", "Offhand", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _tray.Visible = false;
            ExitThread();
        }
    }

    /// <summary>Makes a general screen, and one for each program on this PC that has a ready-made set.</summary>
    static async Task CreateStarterScreensAsync(Store store, AppCatalog catalog)
    {
        var installed = await catalog.Installed.WaitAsync(TimeSpan.FromSeconds(20)).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : []);
        var known = installed.Concat(AppCatalog.Running()).GroupBy(a => a.Exe).ToDictionary(g => g.Key, g => g.First().Path);
        foreach (var template in Templates.All)
        {
            var match = template.Apps.FirstOrDefault(known.ContainsKey);
            if (match is null && !template.IsDefault) continue;
            var screen = Templates.Expand(template);
            if (match is not null && catalog.IconOf(known[match]) is { } icon) screen.Icon = icon;
            store.Save(screen);
        }
        store.Update(s => s.FirstRunDone = true);
    }

    Task OnUiThread(Action action)
    {
        var done = new TaskCompletionSource();
        _ui.Post(_ =>
        {
            try { action(); done.SetResult(); }
            catch (Exception e) { done.SetException(e); }
        }, null);
        return done.Task;
    }

    async void ShowEditor(string? page = null)
    {
        if (_services is not { } s || _quitting) return;
        _editor ??= new WebWindow("Offhand", () => s.EditorUrl, _icon, new Size(1360, 860), s.Store.Settings.EditorBounds,
            b => s.Store.Update(x => x.EditorBounds = b));
        _editor.Present();
        if (!await _editor.LoadAsync(_webViewFolder, _options.WebFolder is not null))
        {
            // Without the WebView2 runtime the editor still works in the normal browser.
            _editor.Hide();
            Process.Start(new ProcessStartInfo(s.EditorUrl) { UseShellExecute = true })?.Dispose();
            return;
        }
        if (page is not null) _editor.Run($"window.offhandPage='{page}';window.dispatchEvent(new Event('offhand-page'))");
    }

    async void ShowDeck()
    {
        if (_services is not { } s || _quitting) return;
        // Reuse the first dashboard that is closed, otherwise open one more.
        var number = Enumerable.Range(1, 99).First(n => !_decks.TryGetValue(n, out var open) || !open.Visible);
        if (!_decks.TryGetValue(number, out var deck))
            deck = _decks[number] = new WebWindow(ForegroundTracker.DeckTitle, () => s.LocalDeckUrl(number), _icon, new Size(520, 900),
                s.Store.Settings.DeckBounds.GetValueOrDefault(number.ToString()), b => s.Store.Update(x => x.DeckBounds[number.ToString()] = b)) { TopMost = true };
        deck.Present();
        if (await deck.LoadAsync(_webViewFolder, _options.WebFolder is not null)) return;
        deck.Hide();
        Process.Start(new ProcessStartInfo(s.LocalDeckUrl(number)) { UseShellExecute = true })?.Dispose();
    }

    async void RestartAsAdmin()
    {
        var arguments = Environment.GetCommandLineArgs().Skip(1).Where((a, i) => a != "--after").Append("--after").Append(Environment.ProcessId.ToString());
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, arguments.Select(a => a.Contains(' ') ? $"\"{a}\"" : a).Aggregate((a, b) => a + " " + b))
            {
                UseShellExecute = true, Verb = "runas",
            })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception) { return; } // the user said no
        await QuitAsync();
    }

    async Task QuitAsync()
    {
        if (_quitting) return;
        _quitting = true;
        _tray.Visible = false;
        foreach (var window in _decks.Values.Append(_editor))
            if (window is not null) { window.ReallyClose = true; window.Close(); }
        if (_services is { } s)
        {
            s.Tracker.Dispose();
            await s.DisposeAsync();
        }
        _showWait.Unregister(null);
        _showSignal.Dispose();
        _tray.Dispose();
        ExitThread();
    }
}
