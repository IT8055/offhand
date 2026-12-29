namespace Offhand.Win;

/// <summary>One key press with its modifiers, such as Ctrl+Shift+Z.</summary>
public sealed record KeyChord(IReadOnlyList<ushort> Modifiers, ushort Key, char? Character = null)
{
    public const ushort Shift = 0xA0, Ctrl = 0xA2, Alt = 0xA4, Win = 0x5B;

    static readonly Dictionary<string, ushort> ModifierNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = Ctrl, ["control"] = Ctrl, ["shift"] = Shift, ["alt"] = Alt, ["option"] = Alt,
        ["win"] = Win, ["windows"] = Win, ["meta"] = Win, ["cmd"] = Win,
        ["rctrl"] = 0xA3, ["rshift"] = 0xA1, ["altgr"] = 0xA5, ["ralt"] = 0xA5,
    };

    public static readonly IReadOnlyDictionary<string, ushort> KeyNames = BuildKeyNames();

    static Dictionary<string, ushort> BuildKeyNames()
    {
        var keys = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            ["Enter"] = 0x0D, ["Return"] = 0x0D, ["Esc"] = 0x1B, ["Escape"] = 0x1B, ["Tab"] = 0x09, ["Space"] = 0x20,
            ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Insert"] = 0x2D, ["Ins"] = 0x2D,
            ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PgUp"] = 0x21, ["PageDown"] = 0x22, ["PgDn"] = 0x22,
            ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
            ["PrintScreen"] = 0x2C, ["Pause"] = 0x13, ["CapsLock"] = 0x14, ["NumLock"] = 0x90, ["ScrollLock"] = 0x91, ["Menu"] = 0x5D,
            ["NumAdd"] = 0x6B, ["NumSubtract"] = 0x6D, ["NumMultiply"] = 0x6A, ["NumDivide"] = 0x6F, ["NumDecimal"] = 0x6E, ["NumEnter"] = 0x0D,
            ["VolumeUp"] = 0xAF, ["VolumeDown"] = 0xAE, ["VolumeMute"] = 0xAD,
            ["MediaNext"] = 0xB0, ["MediaPrev"] = 0xB1, ["MediaStop"] = 0xB2, ["MediaPlay"] = 0xB3,
            ["BrowserBack"] = 0xA6, ["BrowserForward"] = 0xA7, ["BrowserRefresh"] = 0xA8, ["BrowserHome"] = 0xAC,
        };
        for (var i = 1; i <= 24; i++) keys["F" + i] = (ushort)(0x6F + i);
        for (var i = 0; i <= 9; i++) keys["Num" + i] = (ushort)(0x60 + i);
        return keys;
    }

    /// <summary>Punctuation keys by position on a US keyboard, used when the current layout cannot type the character.</summary>
    static readonly Dictionary<char, ushort> UsPunctuation = new()
    {
        [';'] = 0xBA, ['='] = 0xBB, [','] = 0xBC, ['-'] = 0xBD, ['.'] = 0xBE, ['/'] = 0xBF, ['`'] = 0xC0,
        ['['] = 0xDB, ['\\'] = 0xDC, [']'] = 0xDD, ['\''] = 0xDE,
    };

    static readonly Dictionary<string, char> PunctuationNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Comma"] = ',', ["Plus"] = '+', ["Minus"] = '-', ["Equals"] = '=', ["Period"] = '.', ["Slash"] = '/',
        ["Backslash"] = '\\', ["Semicolon"] = ';', ["Quote"] = '\'', ["Backquote"] = '`',
    };

    /// <summary>
    /// Parses "Ctrl+Shift+Z", or several presses in a row such as "Ctrl+K, Ctrl+S".
    /// A chord can be only modifiers ("Shift"), which is useful for hold buttons.
    /// </summary>
    public static bool TryParse(string? text, out List<KeyChord> chords, out string error)
    {
        chords = [];
        error = "";
        if (string.IsNullOrWhiteSpace(text)) { error = "No keys set."; return false; }
        foreach (var part in SplitSequence(text))
        {
            if (!TryParseOne(part, out var chord, out error)) return false;
            chords.Add(chord!);
        }
        return chords.Count > 0;
    }

    static IEnumerable<string> SplitSequence(string text)
    {
        // A comma separates presses unless it is itself the key, as in "Ctrl+," or ",".
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != ',') continue;
            var before = text[start..i].TrimEnd();
            if (before.Length == 0 || before.EndsWith('+')) continue;
            yield return text[start..i].Trim();
            start = i + 1;
        }
        var rest = text[start..].Trim();
        if (rest.Length > 0) yield return rest;
    }

    static bool TryParseOne(string text, out KeyChord? chord, out string error)
    {
        chord = null;
        error = "";
        var modifiers = new List<ushort>();
        var tokens = new List<string>();
        var rest = text;
        // "+" on its own at the end is the plus key: "Ctrl++".
        var plusKey = rest == "+" || rest.EndsWith("++");
        if (plusKey) rest = rest[..^1].TrimEnd('+');
        tokens.AddRange(rest.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (plusKey) tokens.Add("Plus");

        ushort key = 0;
        char? character = null;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (ModifierNames.TryGetValue(token, out var modifier))
            {
                if (!modifiers.Contains(modifier)) modifiers.Add(modifier);
                continue;
            }
            if (key != 0 || character is not null) { error = $"\"{text}\" has more than one main key."; return false; }
            if (KeyNames.TryGetValue(token, out var named)) key = named;
            else if (PunctuationNames.TryGetValue(token, out var punctuation)) character = punctuation;
            else if (token.Length == 1)
            {
                var c = char.ToUpperInvariant(token[0]);
                if (char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c)) key = c;
                else character = token[0];
            }
            else { error = $"\"{token}\" is not a key Offhand knows."; return false; }
        }
        if (key == 0 && character is null && modifiers.Count == 0) { error = "No keys set."; return false; }
        chord = new KeyChord(modifiers, key, character);
        return true;
    }

    /// <summary>Turns a character key into a real key for the keyboard layout of the target window.</summary>
    public (IReadOnlyList<ushort> Modifiers, ushort Key) Resolve(nint layout)
    {
        if (Character is not { } c) return (Modifiers, Key);
        var scan = Native.VkKeyScanExW(c, layout);
        if (scan == -1)
        {
            if (UsPunctuation.TryGetValue(c, out var us)) return (Modifiers, us);
            return c == '+' ? ([.. Modifiers, Shift], (ushort)0xBB) : (Modifiers, (ushort)0);
        }
        var modifiers = Modifiers.ToList();
        void Need(ushort left, ushort right) { if (!modifiers.Contains(left) && !modifiers.Contains(right)) modifiers.Add(left); }
        var state = scan >> 8;
        // In shortcuts such as Ctrl+= the application expects the bare key, so only a plain
        // character gets the extra Shift or AltGr that typing it would need.
        if (Modifiers.Count == 0 || (state & 6) == 6)
        {
            if ((state & 1) != 0) Need(Shift, 0xA1);
            if ((state & 2) != 0) Need(Ctrl, 0xA3);
            if ((state & 4) != 0) Need(Alt, 0xA5);
        }
        return (modifiers, (ushort)(scan & 0xFF));
    }
}
