using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Offhand.Model;

namespace Offhand.SignIn;

/// <summary>
/// Where the sign-in service lives. The real one is in Program Files, where only an administrator can change
/// anything: it runs with full system rights, so a normal program must not be able to swap its files.
/// A test copy uses another folder, and no Windows service.
/// </summary>
public sealed record SignInPlace(string Folder, bool IsReal)
{
    /// <summary>Raised when a new version of the program needs a newer service.</summary>
    public const int Version = 2;

    public const string ServiceName = "OffhandSignIn", DisplayName = "Offhand sign-in";

    public static readonly SignInPlace Installed = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Offhand"), true);

    public string Program => Path.Combine(Folder, "Offhand.exe");
    public string KeysPath => Path.Combine(Folder, "signin.json");

    /// <summary>
    /// The program unpacks its libraries when it starts, normally in the temp folder. For a program with system
    /// rights that must be a folder where nobody else can put a file.
    /// </summary>
    public string UnpackFolder => Path.Combine(Folder, "runtime");

    /// <summary>The program can also be there without the service, see <see cref="App.AdminStart"/>.</summary>
    public bool Exists => IsReal ? HasService : File.Exists(KeysPath);

    static bool HasService
    {
        get
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{ServiceName}");
            return key is not null;
        }
    }

    public string PipeName => IsReal ? "offhand-signin" : "offhand-signin-" + Convert.ToHexStringLower(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Folder.ToLowerInvariant())))[..12];

    /// <summary>The port of the sign-in panel. It is another origin for the browser, so the deck page cannot read its key.</summary>
    public static int PanelPort(int deckPort) => deckPort - 1;
}

public sealed class SignInDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
}

/// <summary>The devices that may sign in, with their keys. Only the system and administrators can read the file.</summary>
public sealed class SignInKeys(SignInPlace place)
{
    sealed class Content
    {
        public int Port { get; set; } = new AppSettings().Port;
        public List<SignInDevice> Devices { get; set; } = [];
    }

    readonly object _gate = new();
    Content _content = new();
    (DateTime, long) _read;

    /// <summary>The port of the deck page.</summary>
    public int Port { get { lock (_gate) return Read().Port; } }

    public List<SignInDevice> Devices { get { lock (_gate) return [.. Read().Devices]; } }

    public string? KeyOf(string id) => Devices.FirstOrDefault(d => d.Id == id)?.Key;

    Content Read()
    {
        var file = new FileInfo(place.KeysPath);
        if (!file.Exists) return _content = new();
        var now = (file.LastWriteTimeUtc, file.Length);
        if (now == _read) return _content;
        try
        {
            _content = JsonSerializer.Deserialize<Content>(Patiently.Do(() => File.ReadAllText(place.KeysPath)), Json.Options) ?? new();
            _read = now;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Log.Write("Could not read the sign-in keys: " + e.Message); }
        return _content;
    }

    public void Allow(SignInDevice device, int port) => Change(c =>
    {
        c.Port = port;
        c.Devices.RemoveAll(d => d.Id == device.Id);
        c.Devices.Add(device);
    });

    public void SetPort(int port) => Change(c => c.Port = port);

    public void Forget(string id) => Change(c => c.Devices.RemoveAll(d => d.Id == id));

    void Change(Action<Content> change)
    {
        lock (_gate)
        {
            var content = Read();
            change(content);
            var temp = place.KeysPath + ".new";
            File.Delete(temp);
            // Closed to others from the start, not only after the keys are in it.
            using (var file = place.IsReal ? new FileInfo(temp).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, SystemOnly()) : File.Create(temp))
                JsonSerializer.Serialize(file, content, Json.Indented);
            Patiently.Do(() => File.Move(temp, place.KeysPath, true));
        }
    }

    static FileSecurity SystemOnly()
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(true, false);
        foreach (var who in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who, null), FileSystemRights.FullControl, AccessControlType.Allow));
        return security;
    }
}

/// <summary>Lines of JSON through a pipe between two programs on this PC.</summary>
sealed class PipeLines(PipeStream pipe) : IDisposable
{
    readonly StreamReader _reader = new(pipe, leaveOpen: true);
    readonly SemaphoreSlim _writing = new(1, 1);

    public async Task WriteAsync(object message, CancellationToken cancel = default)
    {
        var line = JsonSerializer.SerializeToUtf8Bytes(message, Json.Options);
        await _writing.WaitAsync(cancel);
        try
        {
            await pipe.WriteAsync((byte[])[.. line, (byte)'\n'], cancel);
            await pipe.FlushAsync(cancel);
        }
        finally { _writing.Release(); }
    }

    /// <summary>The next message, or null when the other side is gone.</summary>
    public async Task<JsonElement?> ReadAsync(CancellationToken cancel = default)
    {
        while (await _reader.ReadLineAsync(cancel) is { } line)
            try
            {
                using var document = JsonDocument.Parse(line);
                if (document.RootElement.ValueKind == JsonValueKind.Object) return document.RootElement.Clone();
            }
            catch (JsonException) { }
        return null;
    }

    public void Dispose()
    {
        _reader.Dispose();
        _writing.Dispose();
    }

    public static PipeSecurity For(params (WellKnownSidType Who, PipeAccessRights Rights)[] allowed)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        foreach (var (who, rights) in allowed)
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(who, null), rights, AccessControlType.Allow));
        return security;
    }
}
