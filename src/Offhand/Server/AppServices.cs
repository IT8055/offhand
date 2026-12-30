using Offhand.Actions;
using Offhand.Model;
using Offhand.Win;

namespace Offhand.Server;

/// <summary>Everything the app is made of, created once at start.</summary>
public sealed class AppServices : IAsyncDisposable
{
    public required Store Store { get; init; }
    public required ForegroundTracker Tracker { get; init; }
    public required InputInjector Input { get; init; }
    public required AudioService Audio { get; init; }
    public required BrightnessService Brightness { get; init; }
    public required AppCatalog Catalog { get; init; }
    public required ActionRunner Runner { get; init; }
    public required Pairing Pairing { get; init; }
    public required DeckHub Hub { get; init; }
    public required SignIn.SignInLink SignIn { get; init; }
    public required App.Dialogs Dialogs { get; init; }
    public required Action ShowDeckWindow { get; init; }
    public required Action Quit { get; init; }
    public bool LocalOnly { get; init; }

    /// <summary>Lets the editor page use the API. New at every start.</summary>
    public string EditorKey { get; } = Pairing.NewNonce();

    public WebHost Web => _web ??= new WebHost(this);
    WebHost? _web;

    public string EditorUrl => $"http://localhost:{Web.Port}/editor#k={EditorKey}";

    /// <summary>Each dashboard window on this PC is a device of its own, so each can show something different.</summary>
    public string LocalDeckUrl(int number) => $"http://localhost:{Web.Port}/?window={number}#pair={Store.Settings.PairKey}";

    public async ValueTask DisposeAsync()
    {
        SignIn.Dispose();
        Runner.StopAll();
        await Web.DisposeAsync();
        Brightness.Dispose();
        Audio.Dispose();
    }
}
