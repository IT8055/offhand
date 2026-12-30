namespace Offhand.App;

/// <summary>Command line options. All of them are optional.</summary>
public sealed class AppOptions
{
    public string DataFolder { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Offhand");
    public int? Port { get; private set; }

    /// <summary>Only accept connections from this PC.</summary>
    public bool LocalOnly { get; private set; }

    /// <summary>Start in the tray without opening the editor.</summary>
    public bool Minimized { get; private set; }

    /// <summary>Serve the web files from this folder instead of the ones built in. For development.</summary>
    public string? WebFolder { get; private set; }

    /// <summary>Use a test copy of the sign-in service, with its keys in this folder. For development.</summary>
    public string? SignInFolder { get; private set; }

    /// <summary>Wait for this process to close first. Used when restarting.</summary>
    public int? After { get; private set; }

    public static AppOptions Parse(string[] args)
    {
        var options = new AppOptions();
        for (var i = 0; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--data": options.DataFolder = Path.GetFullPath(Next() ?? options.DataFolder); break;
                case "--port": options.Port = int.TryParse(Next(), out var port) ? port : null; break;
                case "--local": options.LocalOnly = true; break;
                case "--minimized": options.Minimized = true; break;
                case "--www": options.WebFolder = Next(); break;
                case "--signin": options.SignInFolder = Next(); break;
                case "--after": options.After = int.TryParse(Next(), out var pid) ? pid : null; break;
            }
        }
        return options;
    }

    /// <summary>Copies with different data folders can run side by side.</summary>
    public string InstanceName => "Offhand-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(DataFolder.ToLowerInvariant())))[..12];
}
