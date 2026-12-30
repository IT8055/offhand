using System.Buffers;
using System.Net.WebSockets;
using System.Text.Json;
using Offhand.Model;

namespace Offhand.Server;

/// <summary>What a device says about itself when it connects. The build is that of its page, see <see cref="Assets.PageBuild"/>.</summary>
public sealed record Introduction(string Id, string Name, string PcNonce, string DeviceNonce, string Proof, bool Pairing, string Build = "");

/// <summary>JSON messages over a WebSocket. Everything after the introduction is encrypted, in both directions.</summary>
public sealed class Wire(WebSocket socket, string address) : IDisposable
{
    SecureChannel? _channel;

    /// <summary>
    /// Asks a device to prove who it is. <paramref name="keyFor"/> checks the proof, and returns the key of the
    /// device or null to refuse it.
    /// </summary>
    public async Task<bool> IntroduceAsync(Func<Introduction, string?> keyFor, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var nonce = Pairing.NewNonce();
        await WriteAsync(new { T = "hello", Nonce = nonce }, timeout.Token);
        if (await ReadAsync(timeout.Token) is not { } m || m.Text("t") != "auth") return false;
        var them = new Introduction(m.Text("id"), m.Text("name"), nonce, m.Text("nonce"), m.Text("proof"), m.Flag("pair"), m.Text("build"));
        if (keyFor(them) is not { } key)
        {
            await WriteAsync(new { T = "denied" }, timeout.Token);
            await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "denied", timeout.Token);
            return false;
        }
        // From here on nothing is readable on the network, in either direction. That the device can read this
        // answer also shows it that it reached the right PC.
        _channel = new SecureChannel(key, nonce, them.DeviceNonce);
        await WriteAsync(new { T = "ok", Build = Assets.PageBuild }, timeout.Token);
        return true;
    }

    public Task WriteAsync(object message, CancellationToken cancel) => WriteAsync(JsonSerializer.SerializeToUtf8Bytes(message, Json.Options), cancel);

    public Task WriteAsync(byte[] json, CancellationToken cancel) => _channel is { } channel
        ? socket.SendAsync(channel.Seal(json), WebSocketMessageType.Binary, true, cancel)
        : socket.SendAsync(json, WebSocketMessageType.Text, true, cancel);

    /// <summary>The next message, or null when the connection has ended.</summary>
    public async Task<JsonElement?> ReadAsync(CancellationToken cancel)
    {
        const int limit = 16 * 1024;
        var buffer = ArrayPool<byte>.Shared.Rent(limit);
        try
        {
            while (true)
            {
                var length = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    if (length >= limit) return null;
                    part = await socket.ReceiveAsync(buffer.AsMemory(length, limit - length), cancel);
                    if (part.MessageType == WebSocketMessageType.Close) return null;
                    length += part.Count;
                } while (!part.EndOfMessage);
                var json = buffer.AsMemory(0, length);
                if (_channel is not null)
                {
                    // Anything that is not encrypted, or was changed or repeated on the way, ends the connection.
                    if (part.MessageType != WebSocketMessageType.Binary || _channel.Open(json.Span) is not { } opened)
                    {
                        Log.Write($"Closed a connection from {address}: a message was not genuine.");
                        return null;
                    }
                    json = opened;
                }
                try
                {
                    using var document = JsonDocument.Parse(json);
                    if (document.RootElement.ValueKind == JsonValueKind.Object) return document.RootElement.Clone();
                }
                catch (JsonException) { } // ignore anything that is not a message
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, true); }
    }

    public void Dispose() => _channel?.Dispose();
}

/// <summary>Reads parts of a message without trusting that they are there, or of the right kind.</summary>
static class MessageParts
{
    public static string Text(this JsonElement m, string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    public static bool Flag(this JsonElement m, string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    public static double Number(this JsonElement m, string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.GetDouble() is var n && double.IsFinite(n) ? n : 0;

    /// <summary>A movement of the pointer or wheel.</summary>
    public static double Distance(this JsonElement m, string name) => Math.Clamp(m.Number(name), -2000, 2000);
    public static int Whole(this JsonElement m, string name, int low, int high) => (int)Math.Clamp(m.Number(name), low, high);
}

/// <summary>Stops an address for a minute after ten wrong answers.</summary>
public sealed class AttemptLimit
{
    readonly Dictionary<string, (int Count, DateTime Until)> _failures = [];

    public bool IsBlocked(string address)
    {
        lock (_failures) return _failures.TryGetValue(address, out var f) && f.Count >= 10 && f.Until > DateTime.UtcNow;
    }

    public void Failed(string address)
    {
        lock (_failures)
        {
            var count = _failures.TryGetValue(address, out var f) && f.Until > DateTime.UtcNow ? f.Count + 1 : 1;
            _failures[address] = (count, DateTime.UtcNow.AddMinutes(1));
        }
    }
}
