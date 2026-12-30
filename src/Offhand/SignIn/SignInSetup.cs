using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Offhand.Model;
using Offhand.Server;

namespace Offhand.SignIn;

/// <summary>What the user asked for in the editor.</summary>
public sealed record SetupRequest(string Do, int Port, SignInDevice? Device = null, string? User = null, int? After = null)
{
    /// <summary>For the sign-in service.</summary>
    public const string Allow = "allow", Update = "update", Remove = "remove";

    /// <summary>For starting Offhand as administrator with Windows.</summary>
    public const string AdminStart = "admin-start", NoAdminStart = "no-admin-start";
}

/// <summary>
/// Adds, updates and removes the service, and the task that starts Offhand as administrator. Windows asks the user to approve that. The normal program starts itself
/// once more with administrator rights and tells that copy through a pipe what to do, so that the key of the
/// device is not in a command line or a file.
/// </summary>
static class SignInSetup
{
    /// <summary>Returns null when it worked, or what went wrong.</summary>
    public static async Task<string?> AskAsync(SignInPlace place, SetupRequest request)
    {
        if (!place.IsReal) { Keys(place, request); return null; } // a test copy: no service, no rights needed
        if (request.Do is not (SetupRequest.Remove or SetupRequest.NoAdminStart) && File.Exists(Path.Combine(AppContext.BaseDirectory, "Offhand.dll")))
            return "This copy of Offhand is made of several files. Only the version in one file can do this.";
        var name = "offhand-setup-" + Guid.NewGuid().ToString("N");
        // An administrator account of its own may do the approving, so it can be another user than this one.
        await using var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0,
            PipeLines.For((WellKnownSidType.BuiltinAdministratorsSid, PipeAccessRights.ReadWrite)));
        Process? helper;
        try { helper = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{SignInCommands.Setup} {name}") { UseShellExecute = true, Verb = "runas" }); }
        catch (System.ComponentModel.Win32Exception) { return "Nothing was changed, because Windows did not get your approval."; }
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            using (helper)
            {
                await pipe.WaitForConnectionAsync(limit.Token);
                using var lines = new PipeLines(pipe);
                await lines.WriteAsync(request, limit.Token);
                return await lines.ReadAsync(limit.Token) is { } answer ? (answer.Text("error") is { Length: > 0 } error ? error : null) : "The setup stopped before it was done.";
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException) { return "The setup did not finish. Try it again."; }
    }

    /// <summary>The copy with administrator rights.</summary>
    public static int RunElevated(string pipeName)
    {
        if (!Environment.IsPrivilegedProcess) return 5;
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        pipe.Connect(10_000);
        using var lines = new PipeLines(pipe);
        return Task.Run(async () =>
        {
            string? error = null;
            try
            {
                var message = await lines.ReadAsync() ?? throw new InvalidOperationException("No request came.");
                var request = System.Text.Json.JsonSerializer.Deserialize<SetupRequest>(message, Model.Json.Options)!;
                await ApplyAsync(request);
            }
            catch (Exception e) { error = e.Message; }
            await lines.WriteAsync(new { Error = error });
            pipe.WaitForPipeDrain();
            return error is null ? 0 : 1;
        }).GetAwaiter().GetResult();
    }

    static async Task ApplyAsync(SetupRequest request)
    {
        var place = SignInPlace.Installed;
        if (request.Do == SetupRequest.Remove) { await RemoveAsync(place); return; }
        if (request.Do is SetupRequest.AdminStart or SetupRequest.NoAdminStart)
        {
            // Another administrator can do the approving. The task would then start Offhand for the wrong person.
            if (request.User != App.AdminStart.CurrentUser) throw new InvalidOperationException("Approve this with your own account.");
            if (request.Do == SetupRequest.AdminStart) await AddAdminStartAsync(place, request);
            else await RemoveAdminStartAsync(place, request.User);
            return;
        }
        if (request.Port is < 1025 or > 65535) throw new InvalidDataException("That port cannot be used.");

        Directory.CreateDirectory(place.Folder);
        var fresh = !place.Exists;
        if (fresh || request.Do == SetupRequest.Update || !File.Exists(place.Program)) await PutProgramAsync(place);
        Keys(place, request);
        if (fresh)
            await RunAsync("sc.exe", "create", SignInPlace.ServiceName, "binPath=", $"\"{place.Program}\" {SignInCommands.Service}", "start=", "auto", "DisplayName=", SignInPlace.DisplayName);
        await RunAsync("sc.exe", "description", SignInPlace.ServiceName, "Lets the phones you chose in Offhand sign in to this PC and answer approval prompts.");
        await RunAsync("sc.exe", "failure", SignInPlace.ServiceName, "reset=", "86400", "actions=", "restart/3000/restart/10000/restart/30000");
        using (var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{SignInPlace.ServiceName}", true) ?? throw new InvalidOperationException("Windows did not add the service."))
            key.SetValue("Environment", new[] { "DOTNET_BUNDLE_EXTRACT_BASE_DIR=" + place.UnpackFolder }, RegistryValueKind.MultiString);

        await OpenPortsAsync(place, request.Port);

        if (!await IsRunningAsync()) await RunAsync("sc.exe", "start", SignInPlace.ServiceName);
        await WaitForPanelAsync(request.Port);
    }

    static void Keys(SignInPlace place, SetupRequest request)
    {
        var keys = new SignInKeys(place);
        if (request is { Do: SetupRequest.Allow, Device: { Id.Length: > 0, Key.Length: 64 } device }) keys.Allow(device, request.Port);
        else if (request.Do == SetupRequest.Update) keys.SetPort(request.Port);
        else if (request.Do == SetupRequest.Remove && !place.IsReal) File.Delete(place.KeysPath);
        else throw new InvalidDataException("The request was not complete.");
    }

    /// <summary>The service and the normal program can both run from there, on two ports.</summary>
    static async Task OpenPortsAsync(SignInPlace place, int port)
    {
        await ClosePortsAsync(place);
        await RunAsync("netsh.exe", "advfirewall", "firewall", "add", "rule", "name=" + SignInPlace.DisplayName, "dir=in", "action=allow", "protocol=TCP",
            $"localport={SignInPlace.PanelPort(port)},{port}", "program=" + place.Program, "profile=private,domain");
    }

    static Task ClosePortsAsync(SignInPlace place) => RunAsync("netsh.exe", false, "advfirewall", "firewall", "delete", "rule", "name=all", "program=" + place.Program);

    static async Task AddAdminStartAsync(SignInPlace place, SetupRequest request)
    {
        if (request.Port is < 1025 or > 65535) throw new InvalidDataException("That port cannot be used.");
        Directory.CreateDirectory(place.Folder);
        await PutProgramAsync(place);
        if (place.Exists && !await IsRunningAsync()) await RunAsync("sc.exe", "start", SignInPlace.ServiceName);
        await OpenPortsAsync(place, request.Port);
        App.AdminStart.Add(request.User!, place.Program);
        // From now on the program has the rights already, without a new sign-in. It waits until the other one is closed.
        if (request.After is { } other) App.AdminStart.Continue([App.AdminStart.FromTask, "--after", other.ToString()], place.Program);
    }

    static async Task RemoveAdminStartAsync(SignInPlace place, string user)
    {
        App.AdminStart.Remove(user);
        if (!place.Exists) await CleanUpAsync(place);
    }

    /// <summary>Puts this version of the program in place, if another one is there now.</summary>
    static async Task PutProgramAsync(SignInPlace place)
    {
        if (IsRunningFrom(place) || (File.Exists(place.Program) && Hash(place.Program).SequenceEqual(Hash(Environment.ProcessPath!)))) return;
        if (place.Exists) await StopAsync();
        await CopyProgramAsync(place);
    }

    static bool IsRunningFrom(SignInPlace place) => place.Program.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);

    static byte[] Hash(string path)
    {
        using var file = File.OpenRead(path);
        return System.Security.Cryptography.SHA256.HashData(file);
    }

    static async Task CopyProgramAsync(SignInPlace place)
    {
        // A program that has just stopped can hold its file for a moment.
        for (var attempt = 0; ; attempt++)
            try { File.Copy(Environment.ProcessPath!, place.Program, true); break; }
            catch (IOException) when (attempt < 20) { await Task.Delay(300); }
        // Windows marks downloaded files. The user has just approved this one.
        File.Delete(place.Program + ":Zone.Identifier");
        if (Directory.Exists(place.UnpackFolder)) Directory.Delete(place.UnpackFolder, true); // of the version before
    }

    static async Task RemoveAsync(SignInPlace place)
    {
        if (place.Exists)
        {
            await StopAsync();
            await RunAsync("sc.exe", "delete", SignInPlace.ServiceName);
        }
        foreach (var file in new[] { place.KeysPath, Path.Combine(place.Folder, "log.txt"), Path.Combine(place.Folder, "log.txt.old") })
            if (File.Exists(file)) Patiently.Do(() => File.Delete(file));
        if (!App.AdminStart.IsUsed()) await CleanUpAsync(place);
    }

    /// <summary>Takes the program away when nothing starts it any more. When it runs right now, it has to stay.</summary>
    static async Task CleanUpAsync(SignInPlace place)
    {
        if (IsRunningFrom(place)) return;
        await ClosePortsAsync(place);
        if (!Directory.Exists(place.Folder)) return;
        // Only what the setup put there. If there is anything else in the folder, it stays.
        for (var attempt = 0; ; attempt++)
            try
            {
                File.Delete(place.Program);
                if (Directory.Exists(place.UnpackFolder)) Directory.Delete(place.UnpackFolder, true);
                if (!Directory.EnumerateFileSystemEntries(place.Folder).Any()) Directory.Delete(place.Folder);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 20) { await Task.Delay(300); }
    }

    static async Task<bool> IsRunningAsync() => (await RunAsync("sc.exe", false, "query", SignInPlace.ServiceName)).Contains(" 4 ");

    static async Task StopAsync()
    {
        await RunAsync("sc.exe", false, "stop", SignInPlace.ServiceName);
        for (var i = 0; i < 40 && !(await RunAsync("sc.exe", false, "query", SignInPlace.ServiceName)).Contains(" 1 "); i++) await Task.Delay(300);
    }

    static async Task WaitForPanelAsync(int deckPort)
    {
        using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        for (var i = 0; i < 50; i++)
        {
            try { if ((await web.GetAsync($"http://127.0.0.1:{SignInPlace.PanelPort(deckPort)}/")).IsSuccessStatusCode) return; }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
            await Task.Delay(400);
        }
        throw new InvalidOperationException($"The service was added, but it does not answer on port {SignInPlace.PanelPort(deckPort)}. Another program may use that port.");
    }

    static Task<string> RunAsync(string program, params string[] arguments) => RunAsync(program, true, arguments);

    /// <summary>Runs a tool of Windows itself, by its full path so that nothing else can take its place.</summary>
    static async Task<string> RunAsync(string program, bool must, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program), arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (must && process.ExitCode != 0) throw new InvalidOperationException($"Windows could not do \"{program} {arguments[0]}\" (code {process.ExitCode}).");
        return output;
    }
}
