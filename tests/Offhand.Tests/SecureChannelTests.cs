using System.Text;
using Offhand.Server;
using Xunit;

namespace Offhand.Tests;

public class SecureChannelTests
{
    static readonly string Key = new('a', 64), PcNonce = new('1', 32), DeviceNonce = new('2', 32);

    static (SecureChannel Pc, SecureChannel Device) Pair(string? deviceKey = null, string? deviceNonce = null) =>
        (new(Key, PcNonce, DeviceNonce), new(deviceKey ?? Key, PcNonce, deviceNonce ?? DeviceNonce, onPc: false));

    static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
    static string? Text(byte[]? bytes) => bytes is null ? null : Encoding.UTF8.GetString(bytes).TrimEnd();

    [Fact]
    public void Messages_go_both_ways()
    {
        var (pc, device) = Pair();
        for (var i = 0; i < 300; i++)
        {
            Assert.Equal($"to device {i}", Text(device.Open(pc.Seal(Bytes($"to device {i}")))));
            Assert.Equal($"to pc {i}", Text(pc.Open(device.Seal(Bytes($"to pc {i}")))));
        }
    }

    [Fact]
    public void A_changed_message_does_not_open()
    {
        var (pc, device) = Pair();
        var box = device.Seal(Bytes("{\"t\":\"tap\"}"));
        for (var i = 0; i < box.Length; i++)
        {
            var changed = (byte[])box.Clone();
            changed[i] ^= 1;
            Assert.Null(pc.Open(changed));
        }
        Assert.Null(pc.Open(box.AsSpan(0, box.Length - 1)));
        Assert.Null(pc.Open([]));
        Assert.NotNull(pc.Open(box)); // the original still does
    }

    [Fact]
    public void Repeated_skipped_and_reflected_messages_do_not_open()
    {
        var (pc, device) = Pair();
        var (first, second, third) = (device.Seal(Bytes("1")), device.Seal(Bytes("2")), device.Seal(Bytes("3")));
        Assert.Equal("1", Text(pc.Open(first)));
        Assert.Null(pc.Open(first));
        Assert.Null(pc.Open(third));
        Assert.Equal("2", Text(pc.Open(second)));
        Assert.Null(pc.Open(pc.Seal(Bytes("sent back"))));
    }

    [Fact]
    public void Other_keys_and_other_connections_cannot_read_it()
    {
        var box = Pair().Pc.Seal(Bytes("secret"));
        Assert.Null(Pair(deviceKey: new string('b', 64)).Device.Open(box));
        Assert.Null(Pair(deviceNonce: new string('3', 32)).Device.Open(box));
    }

    [Fact]
    public void Short_messages_all_have_the_same_length()
    {
        var (pc, _) = Pair();
        Assert.Equal(pc.Seal(Bytes("{\"t\":\"tap\",\"id\":\"a\"}")).Length, pc.Seal(Bytes("{\"t\":\"turn\",\"id\":\"a\",\"d\":-12}")).Length);
    }

    /// <summary>Made by channel.js, so both ends are known to agree.</summary>
    [Fact]
    public void Reads_what_the_web_page_writes()
    {
        var (pc, _) = Pair();
        Assert.Equal("{\"t\":\"tap\",\"id\":\"caf\u00e9\"}", Text(pc.Open(Convert.FromHexString("a98ed1f0dcc6d328f200c11aea2aec72aa38f14cc73a81bf930bdf7227211bf51816cc84cf79f64a94d408b7d8fcfdade814393c07e645df6c3fa2b8d783efdca49df12be8f1532f96b5755841eb33ea"))));
    }
}
