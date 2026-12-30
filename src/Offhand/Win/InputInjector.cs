using System.Runtime.InteropServices;
using static Offhand.Win.Native;

namespace Offhand.Win;

/// <summary>Sends keyboard and mouse input to the program in front.</summary>
public sealed class InputInjector
{
    readonly object _gate = new();
    readonly Dictionary<ushort, int> _held = [];
    readonly HashSet<string> _heldMouse = [];

    static readonly HashSet<ushort> ExtendedKeys =
    [
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0xA3, 0xA5,
        0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3,
    ];

    /// <summary>How long a key stays down. Some programs miss a key that is released instantly.</summary>
    const int PressMs = 8;

    static nint TargetLayout() => GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _));

    /// <summary>Presses and releases a sequence. With count above 1 the last chord repeats, which is what a dial needs.</summary>
    public void Tap(IReadOnlyList<KeyChord> chords, int count = 1)
    {
        lock (_gate)
        {
            var layout = TargetLayout();
            foreach (var chord in chords)
            {
                var (modifiers, key) = chord.Resolve(layout);
                var times = chords.Count == 1 ? Math.Clamp(count, 1, 60) : 1;
                Send(modifiers.Select(m => Key(m, layout, false)));
                if (key != 0)
                    for (var i = 0; i < times; i++)
                    {
                        Send([Key(key, layout, false)]);
                        Thread.Sleep(times > 4 ? 2 : PressMs);
                        Send([Key(key, layout, true)]);
                        if (i + 1 < times) Thread.Sleep(2);
                    }
                else Thread.Sleep(PressMs);
                Send(modifiers.Reverse().Select(m => Key(m, layout, true)));
                if (chords.Count > 1) Thread.Sleep(20);
            }
            // A held button (for example Shift) that shares a key with this chord must stay down.
            Send(_held.Keys.Where(k => chords.Any(c => c.Modifiers.Contains(k))).Select(k => Key(k, layout, false)).ToList());
        }
    }

    public void Press(KeyChord chord)
    {
        lock (_gate)
        {
            var layout = TargetLayout();
            var (modifiers, key) = chord.Resolve(layout);
            foreach (var k in key == 0 ? modifiers : [.. modifiers, key])
            {
                _held[k] = _held.GetValueOrDefault(k) + 1;
                Send([Key(k, layout, false)]);
            }
        }
    }

    public void Release(KeyChord chord)
    {
        lock (_gate)
        {
            var layout = TargetLayout();
            var (modifiers, key) = chord.Resolve(layout);
            var keys = (key == 0 ? modifiers : [.. modifiers, key]).Reverse().ToList();
            foreach (var k in keys)
            {
                if (!_held.TryGetValue(k, out var n)) continue;
                if (n > 1) { _held[k] = n - 1; continue; }
                _held.Remove(k);
                Send([Key(k, layout, true)]);
            }
        }
    }

    /// <summary>Lets go of everything. Used when the app closes so no key is left stuck.</summary>
    public void ReleaseAll()
    {
        lock (_gate)
        {
            var layout = TargetLayout();
            Send(_held.Keys.Reverse().Select(k => Key(k, layout, true)).ToList());
            _held.Clear();
            foreach (var button in _heldMouse.ToList()) MouseButton(button, false);
        }
    }

    /// <summary>
    /// Type with the keys of the keyboard where that is possible, instead of sending characters. The sign-in screen
    /// only takes keys.
    /// </summary>
    public bool RealKeys { get; set; }

    /// <summary>Takes back characters that were typed before, then types. Anything that is not a character is left out.</summary>
    public void Edit(int back, string text)
    {
        const int most = 2000;
        text = string.Concat(text.Where(c => !char.IsControl(c)));
        Backspace(Math.Min(back, most));
        Type(text.Length > most ? text[..most] : text);
    }

    /// <summary>One key press, such as "Left" or "Ctrl+C".</summary>
    public void Key(string keys)
    {
        if (keys.Length <= 40 && KeyChord.TryParse(keys, out var chords, out _) && chords.Count == 1) Tap(chords);
    }

    public void Type(string text)
    {
        lock (_gate)
        {
            var layout = TargetLayout();
            var batch = new List<INPUT>();
            foreach (var c in text.Replace("\r\n", "\n"))
            {
                if (c is '\n' or '\t')
                {
                    var vk = (ushort)(c == '\n' ? 0x0D : 0x09);
                    batch.Add(Key(vk, layout, false));
                    batch.Add(Key(vk, layout, true));
                }
                else if (RealKeys && KeysFor(c, layout) is { } keys)
                {
                    batch.AddRange(keys.Select(k => Key(k, layout, false)));
                    batch.AddRange(keys.Reverse().Select(k => Key(k, layout, true)));
                }
                else
                {
                    batch.Add(Unicode(c, false));
                    batch.Add(Unicode(c, true));
                }
                if (batch.Count < 16) continue;
                Send(batch);
                batch.Clear();
                Thread.Sleep(4);
            }
            Send(batch);
        }
    }

    /// <summary>The keys that make a character in a keyboard layout, or null when there is no key for it or it is an accent that waits for a letter.</summary>
    internal static ushort[]? KeysFor(char c, nint layout)
    {
        const uint waits = 0x80000000;
        var found = VkKeyScanExW(c, layout);
        var (key, with) = ((ushort)(found & 0xFF), found >> 8);
        if (found == -1 || with > 7 || (MapVirtualKeyExW(key, 2, layout) & waits) != 0 && with == 0) return null;
        List<ushort> keys = [];
        if ((with & 2) != 0) keys.Add(KeyChord.Ctrl);
        if ((with & 4) != 0) keys.Add((with & 2) != 0 ? (ushort)0xA5 : KeyChord.Alt); // with Ctrl it is AltGr
        if ((with & 1) != 0) keys.Add(KeyChord.Shift);
        return [.. keys, key];
    }

    /// <summary>Takes back characters that were typed before.</summary>
    public void Backspace(int count)
    {
        const ushort backspace = 0x08;
        lock (_gate)
        {
            var layout = TargetLayout();
            // In small groups, like typing: a pause after each one would make clearing a line take seconds.
            for (; count > 0; count -= 8)
            {
                Send(Enumerable.Range(0, Math.Min(count, 8)).SelectMany(_ => new[] { Key(backspace, layout, false), Key(backspace, layout, true) }));
                Thread.Sleep(4);
            }
        }
    }

    public void MouseButton(string button, bool down)
    {
        var (downFlag, upFlag, data) = button switch
        {
            "right" => (0x0008u, 0x0010u, 0),
            "middle" => (0x0020u, 0x0040u, 0),
            "back" => (0x0080u, 0x0100u, 1),
            "forward" => (0x0080u, 0x0100u, 2),
            _ => (0x0002u, 0x0004u, 0),
        };
        lock (_gate)
        {
            if (down) _heldMouse.Add(button); else _heldMouse.Remove(button);
            Send([Mouse(down ? downFlag : upFlag, data)]);
        }
    }

    public void Click(string button, IReadOnlyList<ushort> modifiers, int times = 1)
    {
        lock (_gate)
        {
            var layout = TargetLayout();
            Send(modifiers.Select(m => Key(m, layout, false)));
            for (var i = 0; i < times; i++)
            {
                MouseButton(button, true);
                Thread.Sleep(PressMs);
                MouseButton(button, false);
                Thread.Sleep(20);
            }
            Send(modifiers.Reverse().Select(m => Key(m, layout, true)));
        }
    }

    /// <summary>Scrolls by whole or partial notches. Positive is up, or right when horizontal.</summary>
    public void Scroll(double notches, bool horizontal, IReadOnlyList<ushort> modifiers)
    {
        lock (_gate)
        {
            var layout = TargetLayout();
            Send(modifiers.Select(m => Key(m, layout, false)));
            Send([Mouse(horizontal ? 0x1000u : 0x0800u, (int)Math.Round(notches * 120))]);
            if (modifiers.Count > 0) Thread.Sleep(PressMs);
            Send(modifiers.Reverse().Select(m => Key(m, layout, true)));
        }
    }

    /// <summary>Moves the pointer from where it is, like a mouse. Windows applies the user's pointer speed.</summary>
    public void Move(int x, int y)
    {
        if (x == 0 && y == 0) return;
        lock (_gate) Send([new INPUT { type = 0, u = new InputUnion { mi = new MOUSEINPUT { dx = x, dy = y, dwFlags = 0x0001 } } }]);
    }

    static INPUT Key(ushort vk, nint layout, bool up)
    {
        uint flags = up ? 2u : 0u;
        if (ExtendedKeys.Contains(vk)) flags |= 1;
        return new INPUT
        {
            type = 1,
            u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKeyExW(vk, 0, layout), dwFlags = flags } },
        };
    }

    static INPUT Unicode(char c, bool up) => new()
    {
        type = 1,
        u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = 4u | (up ? 2u : 0u) } },
    };

    static INPUT Mouse(uint flags, int data) => new()
    {
        type = 0,
        u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data } },
    };

    static void Send(IEnumerable<INPUT> inputs)
    {
        var array = inputs as INPUT[] ?? inputs.ToArray();
        if (array.Length == 0) return;
        if (SendInput((uint)array.Length, array, Marshal.SizeOf<INPUT>()) != array.Length)
            Log.Write($"Windows blocked input (error {Marshal.GetLastWin32Error()}).");
    }
}
