using Offhand.Server;
using Xunit;

namespace Offhand.Tests;

public class PairingTests
{
    const string Phone = "phone12345", Address = "10.0.0.5";

    static bool Join(Pairing pairing, string code, string id = Phone, string address = Address)
    {
        var (nonce, mine) = (Pairing.NewNonce(), Pairing.NewNonce());
        return pairing.Authenticate(address, new Introduction(id, "Phone", nonce, mine, Pairing.Proof(Pairing.DeviceKey(code, id), nonce, mine, id), true)) is not null;
    }

    static bool Return(Pairing pairing, string code, string id = Phone)
    {
        var (nonce, mine) = (Pairing.NewNonce(), Pairing.NewNonce());
        return pairing.Authenticate(Address, new Introduction(id, "Phone", nonce, mine, Pairing.Proof(Pairing.DeviceKey(code, id), nonce, mine, id), false)) is not null;
    }

    [Fact]
    public void The_right_code_pairs_and_the_phone_is_remembered()
    {
        using var t = new TempStore();
        var pairing = new Pairing(t.Store);
        var code = t.Store.Settings.PairCode;
        Assert.False(Return(pairing, code)); // not paired yet
        Assert.False(Join(pairing, "WRONGCODE2345678"));
        Assert.True(Join(pairing, code));
        Assert.True(Return(pairing, code));
    }

    [Fact]
    public void A_new_code_keeps_paired_phones_and_stops_the_old_code()
    {
        using var t = new TempStore();
        var pairing = new Pairing(t.Store);
        var old = t.Store.Settings.PairCode;
        Assert.True(Join(pairing, old));
        pairing.ResetCode();
        Assert.True(Return(pairing, old));
        Assert.False(Join(pairing, old, "another12345"));
    }

    [Fact]
    public void A_recorded_answer_cannot_be_used_again()
    {
        using var t = new TempStore();
        var pairing = new Pairing(t.Store);
        var mine = Pairing.NewNonce();
        var recorded = Pairing.Proof(Pairing.DeviceKey(t.Store.Settings.PairCode, Phone), Pairing.NewNonce(), mine, Phone);
        Assert.Null(pairing.Authenticate(Address, new Introduction(Phone, "Phone", Pairing.NewNonce(), mine, recorded, true)));
    }

    [Fact]
    public void The_qr_key_pairs_too_and_a_new_code_replaces_both()
    {
        using var t = new TempStore();
        var pairing = new Pairing(t.Store);
        var (code, key) = (t.Store.Settings.PairCode, t.Store.Settings.PairKey);
        Assert.Equal(52, key.Length);
        Assert.True(Join(pairing, key));
        Assert.True(Return(pairing, key));
        Assert.True(Join(pairing, code, "typedphone12"));
        pairing.ResetCode();
        Assert.False(Join(pairing, key, "latephone123"));
        Assert.False(Join(pairing, code, "latephone123"));
        Assert.True(Return(pairing, key));
    }

    [Fact]
    public void Removed_devices_are_out_and_guessing_is_slowed_down()
    {
        using var t = new TempStore();
        var pairing = new Pairing(t.Store);
        Assert.True(Join(pairing, t.Store.Settings.PairCode));
        Assert.True(pairing.Forget(Phone));
        Assert.False(Return(pairing, t.Store.Settings.PairCode));
        for (var i = 0; i < 10; i++) Join(pairing, "WRONGCODE2345678", address: "10.0.0.9");
        Assert.True(pairing.IsBlocked("10.0.0.9"));
        Assert.False(pairing.IsBlocked(Address));
    }

    [Fact]
    public void Two_phones_of_one_kind_get_different_names()
    {
        using var t = new TempStore();
        var pairing = new Pairing(t.Store);
        Join(pairing, t.Store.Settings.PairCode);
        Join(pairing, t.Store.Settings.PairCode, "secondphone1");
        Assert.Equal(["Phone", "Phone 2"], t.Store.Settings.Devices.Select(d => d.Name));
    }

    [Fact]
    public void ThePageKnowsWhichVersionItIsFrom()
    {
        var page = System.Text.Encoding.UTF8.GetString(Assets.Web("index.html")!.Value.Data);
        Assert.Matches("^[0-9a-f]{12}$", Assets.PageBuild);
        Assert.Contains($"data-build=\"{Assets.PageBuild}\"", page);
        Assert.DoesNotContain("{build}", page);
    }
}
