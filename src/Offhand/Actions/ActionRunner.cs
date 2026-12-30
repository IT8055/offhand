using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Offhand.Model;
using Offhand.Win;

namespace Offhand.Actions;

/// <summary>The phone that pressed a control. Page changes and messages go back to it.</summary>
public interface IDeckClient
{
    void Navigate(string op, string? target);
    void Toast(string text, bool problem = false);
}

/// <summary>Carries out the actions behind buttons and dials.</summary>
public sealed class ActionRunner(ForegroundTracker tracker, InputInjector input, AudioService audio, BrightnessService brightness, Func<Action, Task> onUiThread)
{
    readonly ConcurrentDictionary<string, bool> _toggles = new();
    readonly ConcurrentDictionary<string, CancellationTokenSource> _macros = new();
    readonly ConcurrentDictionary<string, double> _remainders = new();
    readonly ConcurrentDictionary<string, double> _values = new();
    readonly ConcurrentDictionary<string, string> _picks = new();

    /// <summary>What the macro that is running keeps held down, so it can be let go when the macro ends or is stopped.</summary>
    readonly AsyncLocal<List<ActionDef>?> _macroHolds = new();

    /// <summary>Raised when a value the deck displays may have changed.</summary>
    public event Action? StateChanged;

    public bool IsOn(string controlId) => _toggles.GetValueOrDefault(controlId);
    public bool IsRunning(string controlId) => _macros.ContainsKey(controlId);
    public string? PickOf(string controlId) => _picks.GetValueOrDefault(controlId);

    /// <summary>The number a slider or stepper with its own range is at.</summary>
    public double ValueOf(ActionDef value, string controlId)
    {
        var range = ValueRange.Of(value);
        return range.Snap(_values.TryGetValue(controlId, out var now) ? now : value.Value ?? range.Min);
    }

    static readonly Dictionary<string, string> SystemShortcuts = new()
    {
        ["screenshot"] = "Win+Shift+S", ["screenshotFull"] = "Win+PrintScreen", ["desktop"] = "Win+D", ["taskView"] = "Win+Tab",
        ["newDesktop"] = "Win+Ctrl+D", ["closeDesktop"] = "Win+Ctrl+F4", ["nextDesktop"] = "Win+Ctrl+Right", ["prevDesktop"] = "Win+Ctrl+Left",
        ["snapLeft"] = "Win+Left", ["snapRight"] = "Win+Right", ["snapLayouts"] = "Win+Z",
        ["nextMonitor"] = "Win+Shift+Right", ["prevMonitor"] = "Win+Shift+Left",
        ["emoji"] = "Win+.", ["clipboard"] = "Win+V", ["search"] = "Win+S", ["run"] = "Win+R", ["settings"] = "Win+I",
        ["quickSettings"] = "Win+A", ["notifications"] = "Win+N", ["explorer"] = "Win+E", ["taskManager"] = "Ctrl+Shift+Esc",
        ["switchApp"] = "Alt+Tab", ["project"] = "Win+P", ["dictation"] = "Win+H", ["magnifier"] = "Win+Plus",
    };

    public static bool IsHold(ActionDef? action) => action is { Type: "keys" or "mouse", Mode: "hold" };

    /// <summary>Runs an action. <paramref name="count"/> repeats it, for a dial that moved several steps.</summary>
    public async Task RunAsync(ActionDef? action, IDeckClient? client, string controlId, int count = 1, CancellationToken cancel = default, int depth = 0)
    {
        if (action is null || depth > 12) return;
        cancel.ThrowIfCancellationRequested();
        try
        {
            switch (action.Type)
            {
                case "keys":
                    if (!KeyChord.TryParse(action.Keys, out var chords, out var error)) { client?.Toast(error, true); return; }
                    if (action.Mode is "down" or "up") Latch(action, client);
                    else if (Target(client)) input.Tap(chords, count);
                    break;

                case "text":
                    if (string.IsNullOrEmpty(action.Text)) return;
                    if (action.Mode == "copy")
                    {
                        await onUiThread(() => Clipboard.SetText(action.Text));
                        client?.Toast("Copied");
                        break;
                    }
                    if (!Target(client)) return;
                    if (action.Mode == "paste") await PasteAsync(action.Text, cancel); else input.Type(action.Text);
                    if (action.Enter) { await Task.Delay(30, cancel); input.Tap([new KeyChord([], 0x0D)]); }
                    break;

                case "mouse":
                    if (action.Mode is "down" or "up") Latch(action, client);
                    else if (Target(client)) MouseAction(action, count);
                    break;

                case "scroll":
                    if (Target(client)) Scroll(action, count);
                    break;

                case "open": Open(action); break;
                case "command": await RunCommandAsync(action, client, cancel); break;

                case "focusApp":
                    if (!string.IsNullOrWhiteSpace(action.Target))
                    {
                        var exe = DeckScreen.NormalizeExe(action.Target);
                        if (!WindowList.FocusApp(exe)) Open(action);
                    }
                    break;

                case "media":
                    input.Tap([new KeyChord([], action.Op switch { "next" => 0xB0, "prev" => 0xB1, "stop" => 0xB2, _ => 0xB3 })], count);
                    break;

                case "volume": Volume(action, client, count); break;
                case "brightness": Brightness(action, client, count); break;
                case "system": SystemAction(action, client, count); break;
                case "nav": client?.Navigate(action.Op ?? "page", action.Target); break;
                case "delay": await Task.Delay(Math.Clamp(action.Ms ?? 100, 0, 60_000), cancel); break;

                case "macro":
                    if (depth == 0) StartMacro(action, client, controlId);
                    else await StepsAsync(action, client, controlId, cancel, depth);
                    break;

                case "toggle":
                    var on = !IsOn(controlId);
                    _toggles[controlId] = on;
                    StateChanged?.Invoke();
                    await RunAsync(on ? action.A : action.B ?? action.A, client, controlId, 1, cancel, depth + 1);
                    break;

                case "pair":
                    await RunAsync(action.Right, client, controlId, count, cancel, depth + 1);
                    break;
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or ArgumentException)
        {
            Log.Write($"Action {action.Type} failed: {e.Message}");
            client?.Toast(e is System.ComponentModel.Win32Exception ? $"Could not start {action.Target ?? action.Command()}: {e.Message}" : e.Message, true);
        }
    }

    /// <summary>Turns a dial. <paramref name="ticks"/> is signed: negative is left.</summary>
    public async Task TurnAsync(ActionDef? turn, double speed, int ticks, IDeckClient? client, string controlId)
    {
        if (turn is null || ticks == 0) return;
        var exact = ticks * speed + _remainders.GetValueOrDefault(controlId);
        // A change of direction responds at once instead of first using up the remainder.
        if (Math.Sign(exact) != Math.Sign(ticks)) exact = ticks * speed;
        var steps = (int)Math.Truncate(exact);
        _remainders[controlId] = exact - steps;
        if (steps == 0) return;

        switch (turn.Type)
        {
            case "value": await ChangeValueAsync(turn, ValueOf(turn, controlId) + steps * ValueRange.Of(turn).Step, client, controlId); break;
            case "pair": await RunAsync(steps < 0 ? turn.Left : turn.Right, client, controlId, Math.Min(Math.Abs(steps), 60), depth: 1); break;
            case "volume" or "brightness" or "scroll": await RunAsync(With(turn, "adjust"), client, controlId, steps); break;
            default: await RunAsync(turn, client, controlId, Math.Abs(steps), depth: 1); break;
        }
    }

    /// <summary>Moves a fader to a position from 0 to 1.</summary>
    public void SetLevel(ActionDef? turn, double value, IDeckClient? client)
    {
        value = Math.Clamp(value, 0, 1);
        if (turn?.Type == "volume" && audio.Set(VolumeTarget(turn), value) is null) client?.Toast("That program is not playing sound.", true);
        if (turn?.Type == "brightness") brightness.Set(value * 100);
        StateChanged?.Invoke();
    }

    /// <summary>Moves a slider to a position from 0 to 1.</summary>
    public async Task SlideAsync(ActionDef turn, double position, IDeckClient? client, string controlId)
    {
        if (turn.Type == "value") await ChangeValueAsync(turn, ValueRange.Of(turn).At(position), client, controlId);
        else SetLevel(turn, position, client);
    }

    async Task ChangeValueAsync(ActionDef turn, double value, IDeckClient? client, string controlId)
    {
        value = ValueRange.Of(turn).Snap(value);
        // Pushing against the end, or staying on the same step, does nothing again.
        if (_values.TryGetValue(controlId, out var before) && before == value) return;
        _values[controlId] = value;
        StateChanged?.Invoke();
        await RunAsync(turn.A?.Filled(("value", ValueRange.Text(value))), client, controlId + "/value", depth: 1);
    }

    /// <summary>Chooses from a picker. The deck remembers and shows the choice.</summary>
    public async Task PickAsync(DeckButton picker, string optionId, IDeckClient? client)
    {
        if (picker.Options?.FirstOrDefault(o => o.Id == optionId) is not { } option) return;
        _picks[picker.Id] = option.Id;
        StateChanged?.Invoke();
        await RunAsync(option.Press, client, picker.Id + "/" + option.Id);
    }

    /// <summary>Uses a colour from the colour picker. It has to be exactly six hexadecimal digits.</summary>
    public async Task ColorAsync(DeckButton picker, string color, IDeckClient? client)
    {
        var hex = color.TrimStart('#').ToUpperInvariant();
        if (hex.Length != 6 || !hex.All(char.IsAsciiHexDigit)) return;
        _picks[picker.Id] = "#" + hex;
        StateChanged?.Invoke();
        string Part(int at) => Convert.ToInt32(hex.Substring(at, 2), 16).ToString(CultureInfo.InvariantCulture);
        await RunAsync(picker.Press?.Filled(("value", "#" + hex), ("hex", hex), ("r", Part(0)), ("g", Part(2)), ("b", Part(4))), client, picker.Id);
    }

    // The keyboard control types what is typed on the device, wherever the PC would type it.

    /// <summary>One change to the text: takes back characters from the end, then types new ones.</summary>
    public void Edit(int back, string text, IDeckClient? client)
    {
        text = string.Concat(text.Where(c => !char.IsControl(c)));
        if (back <= 0 && text.Length == 0 || !Target(client)) return;
        input.Backspace(Math.Min(back, MaxEdit));
        input.Type(text.Length > MaxEdit ? text[..MaxEdit] : text);
    }

    const int MaxEdit = 2000;

    /// <summary>One key press from the keyboard control, such as "Left" or "Ctrl+C".</summary>
    public void Key(string keys, IDeckClient? client)
    {
        if (keys.Length > 40 || !KeyChord.TryParse(keys, out var chords, out _) || chords.Count != 1 || !Target(client)) return;
        input.Tap(chords);
    }

    // The trackpad works like a mouse, so it acts on whatever is under the pointer and leaves the focus alone.

    public void MovePointer(double x, double y, string controlId) =>
        input.Move(Whole(x, controlId + "/x"), Whole(y, controlId + "/y"));

    public void ScrollPointer(double x, double y)
    {
        if (y != 0) input.Scroll(y, false, []);
        if (x != 0) input.Scroll(x, true, []);
    }

    public void ClickPointer(string button) => input.Click(button, []);
    public void GrabPointer(bool down) => input.MouseButton("left", down);

    /// <summary>Keeps the part of a pixel that is left over, so slow movements are not lost.</summary>
    int Whole(double amount, string key)
    {
        var exact = amount + _remainders.GetValueOrDefault(key);
        var whole = (int)Math.Truncate(exact);
        _remainders[key] = exact - whole;
        return whole;
    }

    public void Press(ActionDef action, IDeckClient? client)
    {
        if (!Target(client)) return;
        if (action.Type == "mouse") input.MouseButton(action.Op ?? "left", true);
        else if (KeyChord.TryParse(action.Keys, out var chords, out var error)) input.Press(chords[^1]);
        else client?.Toast(error, true);
    }

    public void Release(ActionDef action)
    {
        if (action.Type == "mouse") input.MouseButton(action.Op ?? "left", false);
        else if (KeyChord.TryParse(action.Keys, out var chords, out _)) input.Release(chords[^1]);
    }

    /// <summary>Presses something without letting go, or lets go of it. For macros and on/off buttons.</summary>
    void Latch(ActionDef action, IDeckClient? client)
    {
        var holds = _macroHolds.Value;
        bool Same(ActionDef o) => o.Type == action.Type && o.Keys == action.Keys && o.Op == action.Op;
        if (action.Mode == "up")
        {
            Release(action);
            holds?.RemoveAll(Same);
        }
        else if (holds is null || !holds.Any(Same))
        {
            Press(action, client);
            holds?.Add(action);
        }
    }

    public void StopAll()
    {
        foreach (var macro in _macros.Values) macro.Cancel();
        input.ReleaseAll();
    }

    /// <summary>Level shown on a control that drives volume or brightness.</summary>
    public Level? LevelOf(ActionDef? action) => action?.Type switch
    {
        "volume" => audio.Get(VolumeTarget(action)),
        "brightness" => brightness.Current is { } b ? new Level(b / 100, false) : null,
        _ => null,
    };

    static ActionDef With(ActionDef a, string op) => new()
    {
        Type = a.Type, Op = a.Type == "scroll" ? a.Op : op, Target = a.Target, Step = a.Step, Mods = a.Mods, Invert = a.Invert,
    };

    string VolumeTarget(ActionDef action) => action.Target switch
    {
        null or "" => "master",
        "focused" => tracker.Current.Exe ?? "master",
        "master" or "mic" or "system" => action.Target,
        var app => DeckScreen.NormalizeExe(app),
    };

    /// <summary>Makes sure input will reach the user's program, and explains when Windows will not allow it.</summary>
    bool Target(IDeckClient? client)
    {
        if (!tracker.RestoreTarget())
        {
            client?.Toast("Click into the program you want to control first.", true);
            return false;
        }
        if (tracker.Current.Elevated && !Environment.IsPrivilegedProcess)
            client?.Toast($"{Path.GetFileNameWithoutExtension(tracker.Current.Exe)} runs as administrator, so Windows blocks shortcuts from Offhand. Use \"Restart as administrator\" in the tray menu.", true);
        return true;
    }

    void MouseAction(ActionDef action, int count)
    {
        var modifiers = Modifiers(action.Mods);
        switch (action.Op)
        {
            case "double": input.Click("left", modifiers, 2); break;
            case "wheelUp": input.Scroll(count * (action.Step ?? 1), false, modifiers); break;
            case "wheelDown": input.Scroll(-count * (action.Step ?? 1), false, modifiers); break;
            case "wheelRight": input.Scroll(count * (action.Step ?? 1), true, modifiers); break;
            case "wheelLeft": input.Scroll(-count * (action.Step ?? 1), true, modifiers); break;
            default: input.Click(action.Op ?? "left", modifiers, Math.Min(count, 5)); break;
        }
    }

    void Scroll(ActionDef action, int steps)
    {
        // Turning right scrolls down the page, like turning a real scroll wheel towards you.
        var horizontal = action.Op == "horizontal";
        var notches = steps * (action.Step ?? 1) * (horizontal ? 1 : -1) * (action.Invert ? -1 : 1);
        input.Scroll(notches, horizontal, Modifiers(action.Mods));
    }

    static IReadOnlyList<ushort> Modifiers(string? text) =>
        KeyChord.TryParse(text, out var chords, out _) ? chords[0].Modifiers : [];

    void Volume(ActionDef action, IDeckClient? client, int count)
    {
        var target = VolumeTarget(action);
        var step = action.Step ?? 2;
        var level = action.Op switch
        {
            "mute" => audio.ToggleMute(target),
            "set" => audio.Set(target, (action.Value ?? 50) / 100),
            "down" => audio.Adjust(target, -step * count),
            _ => audio.Adjust(target, step * count),
        };
        if (level is null) client?.Toast(target == "mic" ? "No microphone found." : "That program is not playing sound.", true);
        StateChanged?.Invoke();
    }

    void Brightness(ActionDef action, IDeckClient? client, int count)
    {
        var step = action.Step ?? 5;
        var now = action.Op switch
        {
            "set" => brightness.Set(action.Value ?? 50),
            "down" => brightness.Adjust(-step * count),
            _ => brightness.Adjust(step * count),
        };
        if (now is null) client?.Toast("This monitor does not accept brightness changes.", true);
        StateChanged?.Invoke();
    }

    void SystemAction(ActionDef action, IDeckClient? client, int count)
    {
        var window = tracker.Current.Window;
        switch (action.Op)
        {
            case "lock": Native.LockWorkStation(); return;
            // On a thread of its own, because Windows only returns when the PC is awake again. The pause lets the finger lift.
            case "sleep": new Thread(() => { Thread.Sleep(300); Native.Sleep(); }) { IsBackground = true }.Start(); return;
            case "displayOff": Native.ScreensOff(); return;
            case "minimize": WindowList.Minimize(window); return;
            case "maximize": WindowList.ToggleMaximize(window); return;
            case "close": WindowList.Close(window); return;
            case "onTop":
                WindowList.ToggleOnTop(window);
                client?.Toast(WindowList.IsOnTop(window) ? "Window stays on top" : "Window no longer stays on top");
                return;
        }
        if (action.Op is not null && SystemShortcuts.TryGetValue(action.Op, out var keys) && KeyChord.TryParse(keys, out var chords, out _))
        {
            tracker.RestoreTarget();
            input.Tap(chords, count);
        }
    }

    static void Open(ActionDef action)
    {
        var target = Environment.ExpandEnvironmentVariables(action.Type == "focusApp" ? action.Cwd ?? action.Target ?? "" : action.Target ?? "").Trim().Trim('"');
        if (target.Length == 0) return;
        using var process = Process.Start(new ProcessStartInfo(target)
        {
            UseShellExecute = true,
            Arguments = Environment.ExpandEnvironmentVariables(action.Args ?? ""),
            WorkingDirectory = File.Exists(target) ? Path.GetDirectoryName(target) ?? "" : "",
        });
    }

    /// <summary>
    /// Runs a command line. Problems are always reported to the phone, and the output too if the user asked for it.
    /// Only a macro step that says so waits for the command to finish.
    /// </summary>
    static async Task RunCommandAsync(ActionDef action, IDeckClient? client, CancellationToken cancel)
    {
        var command = action.Command();
        if (command.Length == 0) return;
        var hidden = !action.Visible;
        var encoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        var start = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = hidden,
            RedirectStandardOutput = hidden,
            RedirectStandardError = hidden,
            StandardOutputEncoding = hidden ? encoding : null,
            StandardErrorEncoding = hidden ? encoding : null,
            WorkingDirectory = Environment.ExpandEnvironmentVariables(action.Cwd is { Length: > 0 } cwd ? cwd : "%USERPROFILE%"),
        };
        if (action.Shell == "powershell")
        {
            start.FileName = "powershell.exe";
            foreach (var a in new[] { "-NoProfile", "-Command", command }) start.ArgumentList.Add(a);
        }
        else
        {
            start.FileName = "cmd.exe";
            // One line runs as it is. More lines run one after the other.
            var lines = command.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            start.Arguments = $"/d /s /c \"{string.Join(" & ", lines)}\"";
        }
        var process = Process.Start(start);
        if (process is null) return;
        var finished = Task.Run(async () =>
        {
            using (process)
            {
                var output = hidden ? ReadStartAsync(process.StandardOutput) : Task.FromResult("");
                var errors = hidden ? ReadStartAsync(process.StandardError) : Task.FromResult("");
                await process.WaitForExitAsync();
                if (!hidden) return;
                // A program left running by the command can keep the output open. Do not wait for it.
                await Task.WhenAny(Task.WhenAll(output, errors), Task.Delay(500));
                var said = output.IsCompleted ? output.Result : "";
                var problem = errors.IsCompleted ? errors.Result : "";
                if (process.ExitCode != 0) client?.Toast($"The command ended with error {process.ExitCode}. {(problem.Length > 0 ? problem : said)}".Trim(), true);
                else if (action.Op == "show") client?.Toast(said.Length > 0 ? said : "Done");
            }
        }, CancellationToken.None);
        if (action.Mode == "wait") await finished.WaitAsync(cancel);
    }

    /// <summary>Reads everything, so the program never blocks, and keeps the first part.</summary>
    static async Task<string> ReadStartAsync(StreamReader reader)
    {
        var text = new StringBuilder();
        var buffer = new char[1024];
        while (await reader.ReadAsync(buffer) is > 0 and var n)
            if (text.Length < 300) text.Append(buffer, 0, Math.Min(n, 300 - text.Length));
        return text.ToString().Trim();
    }

    async Task PasteAsync(string text, CancellationToken cancel)
    {
        string? before = null;
        var other = false;
        await onUiThread(() =>
        {
            before = Clipboard.GetText() is { Length: > 0 } copied ? copied : null;
            other = before is null && Clipboard.GetDataObject()?.GetFormats().Length > 0;
            if (!other) Clipboard.SetText(text);
        });
        // A copied picture or file cannot be put back reliably, so leave it alone and type instead.
        if (other) { input.Type(text); return; }
        input.Tap([new KeyChord([KeyChord.Ctrl], 'V')]);
        await Task.Delay(350, cancel);
        if (before is not null) await onUiThread(() => Clipboard.SetText(before));
    }

    void StartMacro(ActionDef action, IDeckClient? client, string controlId)
    {
        // Pressing a running macro again stops it.
        if (_macros.TryGetValue(controlId, out var running)) { running.Cancel(); return; }
        var source = new CancellationTokenSource();
        if (!_macros.TryAdd(controlId, source)) return;
        StateChanged?.Invoke();
        _ = Task.Run(async () =>
        {
            var holds = _macroHolds.Value = [];
            try { await StepsAsync(action, client, controlId, source.Token, 0); }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log.Write("Macro: " + e); client?.Toast("The macro stopped: " + e.Message, true); }
            finally
            {
                foreach (var hold in holds) Release(hold);
                _macros.TryRemove(controlId, out _);
                source.Dispose();
                StateChanged?.Invoke();
            }
        });
    }

    async Task StepsAsync(ActionDef macro, IDeckClient? client, string controlId, CancellationToken cancel, int depth)
    {
        var times = macro.Repeat ?? 1; // -1 repeats until the button is pressed again
        for (var i = 0; times < 0 || i < Math.Min(times, 10_000); i++)
        {
            foreach (var step in macro.Steps ?? [])
            {
                await RunAsync(step, client, controlId + "/step", 1, cancel, depth + 1);
                await Task.Delay(15, cancel);
            }
            if (times < 0) await Task.Delay(30, cancel);
        }
    }
}

static class ActionExtensions
{
    /// <summary>Command lines are stored in the text field.</summary>
    public static string Command(this ActionDef action) => (action.Text ?? "").Trim();
}
