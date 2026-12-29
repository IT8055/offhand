using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using Offhand.Model;

namespace Offhand.Win;

public sealed record KnownApp(string Name, string Exe, string Path);

/// <summary>Finds programs to assign screens to, and their icons.</summary>
public sealed class AppCatalog(ImageStore images)
{
    readonly ConcurrentDictionary<string, string?> _icons = new(StringComparer.OrdinalIgnoreCase);
    readonly Lazy<Task<List<KnownApp>>> _installed = new(ScanStartMenu);

    /// <summary>Programs in the Start menu.</summary>
    public Task<List<KnownApp>> Installed => _installed.Value;

    public static List<KnownApp> Running() => WindowList.All().DistinctBy(w => w.Exe)
        .Select(w => new KnownApp(FriendlyName(w.Path), w.Exe, w.Path)).OrderBy(a => a.Name).ToList();

    public static string FriendlyName(string path)
    {
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            if (!string.IsNullOrWhiteSpace(info.FileDescription) && info.FileDescription.Length < 40) return info.FileDescription.Trim();
        }
        catch (IOException) { }
        return Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>Icon of a program as an "img:" reference, or null.</summary>
    public string? IconOf(string? path) => path is null ? null : _icons.GetOrAdd(path, p =>
    {
        try
        {
            using var icon = Icon.ExtractIcon(p, 0, 96) ?? Icon.ExtractAssociatedIcon(p);
            if (icon is null) return null;
            using var bitmap = icon.ToBitmap();
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            return images.Add(stream.ToArray());
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    });

    static Task<List<KnownApp>> ScanStartMenu()
    {
        var done = new TaskCompletionSource<List<KnownApp>>();
        // The shortcut reader is a COM object that needs a single-threaded apartment.
        var thread = new Thread(() =>
        {
            try { done.SetResult(Scan()); }
            catch (Exception e) { Log.Write("Start menu scan: " + e.Message); done.SetResult([]); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    static List<KnownApp> Scan()
    {
        var apps = new Dictionary<string, KnownApp>(StringComparer.OrdinalIgnoreCase);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var root in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
        {
            var dir = Environment.GetFolderPath(root);
            if (!Directory.Exists(dir)) continue;
            foreach (var link in Directory.EnumerateFiles(dir, "*.lnk", options))
            {
                string target;
                try { target = shell.CreateShortcut(link).TargetPath; }
                catch (Exception) { continue; } // damaged shortcut
                if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target)) continue;
                var name = Path.GetFileNameWithoutExtension(link);
                if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                // Several shortcuts can start one program. The shortest name is usually the program itself.
                if (!apps.TryGetValue(target, out var known) || name.Length < known.Name.Length)
                    apps[target] = new KnownApp(name, Path.GetFileName(target).ToLowerInvariant(), target);
            }
        }
        foreach (var path in ProgramsUsedBefore())
            if (!apps.ContainsKey(path)) apps[path] = new KnownApp(FriendlyName(path), Path.GetFileName(path).ToLowerInvariant(), path);
        return apps.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Windows remembers the names of programs that were started. This finds the ones without a Start menu
    /// entry, such as programs installed through Steam.
    /// </summary>
    static IEnumerable<string> ProgramsUsedBefore()
    {
        const string suffix = ".FriendlyAppName";
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache");
        string[] skip = [Environment.GetFolderPath(Environment.SpecialFolder.Windows), Path.GetTempPath(), @"\Downloads\", @"\Package Cache\", "uninst", "setup", "installer"];
        return (key?.GetValueNames() ?? []).Where(n => n.EndsWith(".exe" + suffix, StringComparison.OrdinalIgnoreCase))
            .Select(n => n[..^suffix.Length])
            .Where(p => !skip.Any(s => p.Contains(s, StringComparison.OrdinalIgnoreCase)) && File.Exists(p)).ToList();
    }
}
