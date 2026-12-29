using System.Security.Cryptography;
using System.Text;
using Offhand.Model;

namespace Offhand.Server;

/// <summary>
/// Decides which phones may use the deck. The QR code holds a secret key (in the part of the address that
/// browsers do not send), and phones prove they know it by answering a challenge. Someone without a camera can
/// type the shorter code instead. Neither of them, nor any key made from them, is ever sent over the network.
/// </summary>
public sealed class Pairing(Store store)
{
    const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ"; // 32 characters that are hard to confuse
    readonly Dictionary<string, (int Count, DateTime Until)> _failures = [];

    public event Action? DevicesChanged;
    public event Action<PairedDevice>? NewDevice;

    /// <summary>80 random bits, short enough to type and too many to guess from recorded traffic.</summary>
    public static string NewCode() => RandomText(16);

    /// <summary>The key in the QR code: 260 random bits, as strong as the encryption it is used for.</summary>
    public static string NewQrKey() => RandomText(52);

    static string RandomText(int length) => string.Concat(RandomNumberGenerator.GetBytes(length).Select(b => Alphabet[b & 31]));

    public static string Clean(string code) =>
        string.Concat(code.ToUpperInvariant().Where(c => Alphabet.Contains(c)));

    public static string NewNonce() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>The key a device gets when it pairs. Both sides can work it out, so it is never sent.</summary>
    public static string DeviceKey(string pairCode, string deviceId) => Hmac(Encoding.UTF8.GetBytes(Clean(pairCode)), "offhand-device:" + deviceId);

    /// <summary>Covers the random numbers of both sides, so an answer is only good for one connection.</summary>
    public static string Proof(string deviceKey, string nonce, string deviceNonce, string deviceId) => Hmac(Convert.FromHexString(deviceKey), $"{nonce}:{deviceNonce}:{deviceId}");

    static string Hmac(byte[] key, string message) => Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(message)));

    static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public bool IsBlocked(string address)
    {
        lock (_failures) return _failures.TryGetValue(address, out var f) && f.Count >= 10 && f.Until > DateTime.UtcNow;
    }

    void Failed(string address)
    {
        lock (_failures)
        {
            var count = _failures.TryGetValue(address, out var f) && f.Until > DateTime.UtcNow ? f.Count + 1 : 1;
            _failures[address] = (count, DateTime.UtcNow.AddMinutes(1));
        }
    }

    /// <summary>Checks a device. With <paramref name="pairing"/> it proves knowledge of the QR key or the code, and is remembered.</summary>
    public PairedDevice? Authenticate(string address, string id, string name, string nonce, string deviceNonce, string proof, bool pairing)
    {
        if (id.Length is < 8 or > 64 || !id.All(char.IsAsciiLetterOrDigit)) return null;
        if (deviceNonce.Length != 32 || !deviceNonce.All(char.IsAsciiHexDigitLower)) return null;
        PairedDevice? added = null;
        var device = store.Update(settings =>
        {
            var known = settings.Devices.FirstOrDefault(d => d.Id == id);
            string?[] possible = pairing ? [DeviceKey(settings.PairKey, id), DeviceKey(settings.PairCode, id)] : [known?.Key];
            var key = possible.FirstOrDefault(k => k is not null && Same(Proof(k, nonce, deviceNonce, id), proof));
            if (key is null) return null;
            if (known is null)
            {
                known = added = new PairedDevice { Id = id, Paired = DateTime.UtcNow, Name = Unique(Shorten(name), settings.Devices) };
                settings.Devices.Add(known);
            }
            known.Key = key;
            known.LastSeen = DateTime.UtcNow;
            return known;
        });
        if (device is null) Failed(address);
        if (added is not null) NewDevice?.Invoke(added);
        if (device is not null) DevicesChanged?.Invoke();
        return device;
    }

    /// <summary>Renames a device, or sets the screen it always shows. An empty screen id means: follow the program in front.</summary>
    public bool Configure(string id, string? name, string? show)
    {
        var found = store.Update(s =>
        {
            if (s.Devices.FirstOrDefault(d => d.Id == id) is not { } device) return false;
            if (!string.IsNullOrWhiteSpace(name)) device.Name = Shorten(name);
            if (show is not null) device.Show = show.Length > 0 ? show : null;
            return true;
        });
        if (found) DevicesChanged?.Invoke();
        return found;
    }

    /// <summary>Two phones of the same kind report the same name. Number them so they can be told apart.</summary>
    static string Unique(string name, List<PairedDevice> devices)
    {
        var result = name;
        for (var n = 2; devices.Any(d => d.Name.Equals(result, StringComparison.OrdinalIgnoreCase)); n++) result = $"{name} {n}";
        return result;
    }

    static string Shorten(string name)
    {
        name = name.Trim();
        return name.Length == 0 ? "Device" : name.Length > 40 ? name[..40] : name;
    }

    public bool Forget(string id)
    {
        var removed = store.Update(s => s.Devices.RemoveAll(d => d.Id == id) > 0);
        if (removed) DevicesChanged?.Invoke();
        return removed;
    }

    /// <summary>A new code stops old QR codes from pairing. Phones that are already paired keep working.</summary>
    public void ResetCode() => store.Update(s => (s.PairCode, s.PairKey) = (NewCode(), NewQrKey()));
}
