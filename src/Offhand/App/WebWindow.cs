using Offhand.Win;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Offhand.App;

/// <summary>A window that shows one of Offhand's own pages. Closing it only hides it.</summary>
public sealed class WebWindow : Form
{
    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(23, 27, 31) };
    readonly Func<string> _url;
    readonly Action<int[]> _saveBounds;
    readonly string _host;
    bool _ready;

    /// <summary>Set when the app is quitting, so the window really closes.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ReallyClose { get; set; }

    public WebWindow(string title, Func<string> url, Icon icon, Size size, int[]? bounds, Action<int[]> saveBounds)
    {
        (_url, _saveBounds, _host) = (url, saveBounds, "localhost");
        Text = title;
        Icon = icon;
        BackColor = Color.FromArgb(23, 27, 31);
        MinimumSize = new Size(360, 320);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = size;
        StartPosition = FormStartPosition.CenterScreen;
        if (bounds is [var x, var y, var w, var h] && w > 200 && h > 200 &&
            Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(x, y, w, h))))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(x, y, w, h);
        }
        KeyPreview = true;
        Controls.Add(_web);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var dark = 1;
        Native.DwmSetWindowAttribute(Handle, 20 /* dark title bar */, ref dark, 4);
    }

    /// <summary>Loads the page. Returns false when the WebView2 runtime is missing.</summary>
    public async Task<bool> LoadAsync(string profileFolder, bool devTools)
    {
        if (_ready) return true;
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, profileFolder);
            await _web.EnsureCoreWebView2Async(environment);
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException)
        {
            Log.Write("WebView2: " + e.Message);
            return false;
        }
        var core = _web.CoreWebView2;
        // The editor records shortcuts, so the page must see keys such as Ctrl+P first.
        core.Settings.AreBrowserAcceleratorKeysEnabled = devTools;
        core.Settings.AreDevToolsEnabled = devTools;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.NavigationStarting += (_, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var to) && to.Host != _host) e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.ContainsFullScreenElementChanged += (_, _) => SetFullScreen(core.ContainsFullScreenElement);
        core.Navigate(_url());
        _ready = true;
        return true;
    }

    public async void Run(string script)
    {
        if (_ready) await _web.CoreWebView2.ExecuteScriptAsync(script);
    }

    void SetFullScreen(bool on)
    {
        FormBorderStyle = on ? FormBorderStyle.None : FormBorderStyle.Sizable;
        WindowState = on ? FormWindowState.Maximized : FormWindowState.Normal;
    }

    public void Present()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        ForegroundTracker.Activate(Handle);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (FormBorderStyle != FormBorderStyle.None)
        {
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _saveBounds([b.X, b.Y, b.Width, b.Height]);
        }
        if (!ReallyClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }
}
