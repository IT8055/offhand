using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Offhand.Server;

/// <summary>
/// Encrypts everything between the PC and one device with AES-256-GCM. The keys come from the secret in the QR
/// code, which never crosses the network, and from a random number of each side, so every connection has new ones.
/// Each direction has its own key and counts its messages. A changed, repeated, missing or reordered message
/// does not open. The web page has the same thing in channel.js.
/// </summary>
public sealed class SecureChannel : IDisposable
{
    const int Tag = 16, Block = 64;
    readonly AesGcm _seal, _open;
    long _sealed, _opened;

    public SecureChannel(string deviceKey, string pcNonce, string deviceNonce, bool onPc = true)
    {
        AesGcm Key(string way) => new(HMACSHA256.HashData(Convert.FromHexString(deviceKey), Encoding.UTF8.GetBytes($"offhand-{way}:{pcNonce}:{deviceNonce}")), Tag);
        var (toDevice, toPc) = (Key("to-device"), Key("to-pc"));
        (_seal, _open) = onPc ? (toDevice, toPc) : (toPc, toDevice);
    }

    static byte[] Nonce(long count)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), count);
        return nonce;
    }

    /// <summary>Encrypts a JSON message. Spaces are added at the end so its length says little about what it is.</summary>
    public byte[] Seal(ReadOnlySpan<byte> json)
    {
        var plain = new byte[(json.Length / Block + 1) * Block];
        json.CopyTo(plain);
        plain.AsSpan(json.Length).Fill((byte)' ');
        var box = new byte[plain.Length + Tag];
        _seal.Encrypt(Nonce(_sealed++), plain, box.AsSpan(0, plain.Length), box.AsSpan(plain.Length));
        return box;
    }

    /// <summary>Decrypts the next message, or returns null when it is not exactly what the other side sent next.</summary>
    public byte[]? Open(ReadOnlySpan<byte> box)
    {
        if (box.Length < Tag) return null;
        var plain = new byte[box.Length - Tag];
        try { _open.Decrypt(Nonce(_opened), box[..^Tag], box[^Tag..], plain); }
        catch (AuthenticationTagMismatchException) { return null; }
        _opened++;
        return plain;
    }

    public void Dispose()
    {
        _seal.Dispose();
        _open.Dispose();
    }
}
