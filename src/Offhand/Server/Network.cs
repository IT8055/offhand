using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Offhand.Server;

/// <summary>PublicNetwork: Windows treats the network as public, where Offhand does not open itself.</summary>
public enum FirewallState { Open, Blocked, PublicNetwork }

public sealed record FirewallRule(bool Enabled, bool Inbound, bool Allow, int Protocol, string? Ports, int Profiles);

/// <summary>Addresses phones can use, and the Windows Firewall rule that lets them in.</summary>
public static class Network
{
    public const string RuleName = "Offhand";

    /// <summary>IPv4 addresses of this PC. The one used to reach the network comes first.</summary>
    public static List<string> Addresses()
    {
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
            .Select(a => a.Address.ToString()).Distinct().ToList();
        if (Preferred() is { } best && addresses.Remove(best)) addresses.Insert(0, best);
        return addresses;
    }

    static string? Preferred()
    {
        try
        {
            // Connecting a UDP socket sends nothing. It only asks Windows which address it would use.
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("192.0.2.1", 9);
            return (socket.LocalEndPoint as IPEndPoint)?.Address.ToString();
        }
        catch (SocketException) { return null; }
    }

    /// <summary>True for this PC, and for addresses that only exist inside a home or office network.</summary>
    public static bool IsHome(IPAddress? address)
    {
        if (address is null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6) return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>
    /// Accepts only addresses that really are this PC. A web page elsewhere could otherwise point its own name
    /// at this PC and talk to the deck through the user's browser.
    /// </summary>
    public static bool IsOwnHost(string host)
    {
        host = host.Trim('[', ']');
        if (IPAddress.TryParse(host, out _) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        var name = Dns.GetHostName();
        if (host.Equals(name, StringComparison.OrdinalIgnoreCase) || host.Equals(name + ".local", StringComparison.OrdinalIgnoreCase)) return true;
        var domain = IPGlobalProperties.GetIPGlobalProperties().DomainName;
        return domain.Length > 0 && host.Equals($"{name}.{domain}", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads whether Windows Firewall lets devices reach this program. The name of a rule says nothing: dismissing
    /// the Windows prompt leaves a "block" rule with the program's name, and that wins over any other rule.
    /// </summary>
    public static Task<FirewallState> FirewallAsync(int port) => Task.Run(() =>
    {
        try
        {
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")!)!;
            int current = policy.CurrentProfileTypes;
            List<FirewallRule> rules = RulesFor(policy, Environment.ProcessPath!);
            var on = new[] { Domain, Private, Public }.Where(p => (current & p) != 0 && (bool)policy.FirewallEnabled[p]).Sum();
            return Judge(rules, current, on, port);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or UnauthorizedAccessException)
        {
            Log.Write("Firewall check: " + e.Message);
            return FirewallState.Blocked; // show the notice rather than stay silent
        }
    });

    internal static List<FirewallRule> RulesFor(dynamic policy, string path)
    {
        var rules = new List<FirewallRule>();
        foreach (var rule in policy.Rules)
        {
            string? program = rule.ApplicationName;
            if (program is null || !program.Equals(path, StringComparison.OrdinalIgnoreCase)) continue;
            rules.Add(new FirewallRule(rule.Enabled, rule.Direction == 1, rule.Action == 1, rule.Protocol, rule.LocalPorts, rule.Profiles));
        }
        return rules;
    }

    public const int Domain = 1, Private = 2, Public = 4, Tcp = 6, AnyProtocol = 256;

    public static FirewallState Judge(IEnumerable<FirewallRule> rules, int currentProfiles, int profilesWithFirewall, int port)
    {
        var mine = rules.Where(r => r.Enabled && r.Inbound && r.Protocol is Tcp or AnyProtocol && CoversPort(r.Ports, port)).ToList();
        bool Open(int profile) => (profilesWithFirewall & profile) == 0 ||
            (mine.Any(r => r.Allow && (r.Profiles & profile) != 0) && !mine.Any(r => !r.Allow && (r.Profiles & profile) != 0));
        var profiles = new[] { Domain, Private, Public }.Where(p => (currentProfiles & p) != 0).ToList();
        if (profiles.Any(Open)) return FirewallState.Open;
        return profiles.Count > 0 && profiles.All(p => p == Public) ? FirewallState.PublicNetwork : FirewallState.Blocked;
    }

    static bool CoversPort(string? ports, int port) => string.IsNullOrEmpty(ports) || ports.Split(',').Any(part =>
        part.Trim() == "*" || (part.Split('-') is [var from, .. var rest] && int.TryParse(from, out var first) && port >= first && port <= (rest is [var to] && int.TryParse(to, out var last) ? last : first)));

    /// <summary>
    /// Adds the rule. Windows asks for administrator approval. The rule covers this program and port only, and
    /// only private and work networks. The copy in Program Files also needs the port of the sign-in panel. Older rules for this program go first, because a "block" rule left by
    /// the Windows prompt would win over it.
    /// </summary>
    public static async Task<bool> OpenFirewallAsync(int port)
    {
        var exe = Environment.ProcessPath!;
        var ports = exe.Equals(SignIn.SignInPlace.Installed.Program, StringComparison.OrdinalIgnoreCase) ? $"{SignIn.SignInPlace.PanelPort(port)},{port}" : port.ToString();
        var script = $"netsh advfirewall firewall delete rule name=all program=\"{exe}\" & " +
                     $"netsh advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=TCP localport={ports} program=\"{exe}\" profile=private,domain";
        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /s /c \"{script}\"")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process is null) return false;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // the user said no
    }
}
