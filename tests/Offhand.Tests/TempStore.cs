using Offhand.Model;

namespace Offhand.Tests;

/// <summary>A store in a folder of its own, removed afterwards.</summary>
sealed class TempStore : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("offhand-test-").FullName;
    public Store Store { get; }

    public TempStore() => Store = new Store(_dir);
    public Store Reopen() => new(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    public DeckScreen Add(string name, string[] apps, Action<DeckScreen>? change = null)
    {
        var screen = new DeckScreen { Name = name, Apps = [.. apps], Pages = [new ButtonPage { Name = "Page", Buttons = [new DeckButton { Label = "A", Press = ActionDef.ForKeys("Ctrl+S") }] }] };
        change?.Invoke(screen);
        return Store.Save(screen);
    }
}
