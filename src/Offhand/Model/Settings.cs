namespace Offhand.Model;

public sealed class AppSettings
{
    public int Port { get; set; } = 8777;

    /// <summary>Secret in the QR code. A phone needs it once, to pair.</summary>
    public string PairCode { get; set; } = "";

    /// <summary>The key inside the QR code.</summary>
    public string PairKey { get; set; } = "";

    /// <summary>While the editor is in front, phones show the screen being edited.</summary>
    public bool FollowEditor { get; set; } = true;

    /// <summary>Ask GitHub for the newest version number when the editor opens.</summary>
    public bool CheckUpdates { get; set; } = true;

    public string? Theme { get; set; }
    public bool FirstRunDone { get; set; }
    public List<string> ScreenOrder { get; set; } = [];
    public List<PairedDevice> Devices { get; set; } = [];
    public int[]? EditorBounds { get; set; }

    /// <summary>Devices that were removed while the sign-in service did not run. It still has to forget them.</summary>
    public List<string> ForgetSignIn { get; set; } = [];

    /// <summary>The sound output that was last chosen for each combination of screens.</summary>
    public Dictionary<string, string> SoundForScreens { get; set; } = [];

    /// <summary>Position of each dashboard window on this PC, by its number.</summary>
    public Dictionary<string, int[]> DeckBounds { get; set; } = [];
}

public sealed class PairedDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";

    /// <summary>Screen this device always shows. Null means it follows the program in front.</summary>
    public string? Show { get; set; }

    public DateTime Paired { get; set; }
    public DateTime LastSeen { get; set; }
}
