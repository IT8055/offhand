using System.Net;
using Microsoft.AspNetCore.Http;
using Offhand.Server;
using Xunit;

namespace Offhand.Tests;

public class NetworkTests
{
    static FirewallRule Rule(bool allow, int profiles, string? ports = "*", bool enabled = true) => new(enabled, true, allow, Network.Tcp, ports, profiles);
    static FirewallState On(int network, params FirewallRule[] rules) => Network.Judge(rules, network, 7, 8777);

    [Fact]
    public void Devices_get_in_only_when_a_rule_allows_it()
    {
        Assert.Equal(FirewallState.Blocked, On(Network.Private));
        Assert.Equal(FirewallState.Open, On(Network.Private, Rule(true, Network.Private | Network.Domain, "8777")));
        Assert.Equal(FirewallState.Blocked, On(Network.Private, Rule(true, Network.Private, "9000")));
        Assert.Equal(FirewallState.Open, On(Network.Private, Rule(true, Network.Private, "8000-9000")));
        Assert.Equal(FirewallState.Blocked, On(Network.Private, Rule(true, Network.Private, enabled: false)));
        Assert.Equal(FirewallState.Open, Network.Judge([], Network.Private, 0, 8777)); // the firewall is off
    }

    [Fact]
    public void A_block_rule_from_the_windows_prompt_wins() =>
        Assert.Equal(FirewallState.Blocked, On(Network.Private, Rule(true, Network.Private), Rule(false, Network.Private)));

    [Fact]
    public void A_public_network_is_explained() =>
        Assert.Equal(FirewallState.PublicNetwork, On(Network.Public, Rule(true, Network.Private | Network.Domain)));

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("10.0.0.5", false)]
    [InlineData("::ffff:10.0.0.5", false)]
    public void Only_this_pc_can_use_the_editor(string from, bool allowed)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(from);
        Assert.Equal(allowed, WebHost.IsLocal(http));
    }

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("evil.example", false)]
    public void Other_names_for_this_pc_are_refused(string host, bool allowed) => Assert.Equal(allowed, Network.IsOwnHost(host));
}
