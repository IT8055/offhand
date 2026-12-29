namespace Offhand;

/// <summary>Small rolling text log in the data folder.</summary>
public static class Log
{
    static readonly object Gate = new();
    static string? _path;

    public static void Start(string root)
    {
        Directory.CreateDirectory(root);
        _path = Path.Combine(root, "log.txt");
        try
        {
            if (File.Exists(_path) && new FileInfo(_path).Length > 1_000_000) File.Move(_path, _path + ".old", true);
        }
        catch (IOException) { }
    }

    public static void Write(string message)
    {
        System.Diagnostics.Debug.WriteLine(message);
        if (_path is null) return;
        lock (Gate)
        {
            try { File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}"); }
            catch (IOException) { }
        }
    }
}
