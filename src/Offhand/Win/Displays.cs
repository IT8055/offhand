using System.Runtime.InteropServices;

namespace Offhand.Win;

/// <summary>A monitor or TV that is connected, whether or not Windows is using it.</summary>
public sealed record DisplayInfo(string Key, string Name, string Detail, bool Active);

/// <summary>Lists the screens of this PC and changes which of them are used.</summary>
public static class Displays
{
    const uint All = 1, InUse = 2;
    const uint Apply = 0x80, OnlyTest = 0x40, Extend = 0x4, Remembered = 0x10, Supplied = 0x20, Save = 0x200, Adjust = 0x400;
    const uint NoMode = 0xFFFFFFFF;

    public static List<DisplayInfo> List()
    {
        var (all, _) = Query(All);
        var (active, modes) = Query(InUse);
        var list = new List<DisplayInfo>();
        foreach (var path in all)
        {
            if (path.target.available == 0) continue;
            var name = NameOf(path.target);
            if (string.IsNullOrEmpty(name.path) || list.Any(d => d.Key == name.path)) continue;
            var details = new List<string> { Socket(name.technology) };
            var on = false;
            foreach (var a in active.Where(a => a.target.id == path.target.id && a.target.adapter.Equals(path.target.adapter)))
            {
                on = true;
                if (a.source.mode < modes.Length && modes[a.source.mode].type == 1) details.Add($"{modes[a.source.mode].width} x {modes[a.source.mode].height}");
                if (a.target.refreshDenominator > 0) details.Add($"{Math.Round((double)a.target.refreshNumerator / a.target.refreshDenominator)} Hz");
            }
            list.Add(new DisplayInfo(name.path, string.IsNullOrWhiteSpace(name.name) ? details[0] + " screen" : name.name.Trim(), string.Join(", ", details), on));
        }
        return list;
    }

    /// <summary>Uses every connected screen, next to each other.</summary>
    public static void UseAll()
    {
        var error = SetDisplayConfig(0, null, 0, null, Apply | Extend);
        if (error != 0) throw new InvalidOperationException($"Windows could not use all screens (error {error}).");
    }

    /// <summary>Uses only this screen.</summary>
    public static void UseOnly(string key)
    {
        PATH[] only = [PathTo(key)];
        // First ask for the settings Windows remembers for this screen on its own.
        if (SetDisplayConfig(1, only, 0, null, Apply | Remembered) == 0) return;
        // Nothing remembered: let Windows choose, save that, then use the fastest refresh rate.
        var error = SetDisplayConfig(1, only, 0, null, Apply | Supplied | Save | Adjust);
        if (error != 0) throw new InvalidOperationException($"Windows could not change the screen (error {error}).");
        UseFastestRate();
    }

    /// <summary>Asks Windows whether it could use only this screen, without changing anything.</summary>
    internal static bool CanUseOnly(string key) => SetDisplayConfig(1, [PathTo(key)], 0, null, OnlyTest | Supplied | Adjust) == 0;

    /// <summary>The way from the graphics card to a screen, with everything else left for Windows to choose.</summary>
    static PATH PathTo(string key)
    {
        var path = Query(All).Paths.Where(p => p.target.available != 0 && NameOf(p.target).path == key).OrderBy(p => p.source.id).Cast<PATH?>().FirstOrDefault()
            ?? throw new InvalidOperationException("That screen is not detected. Turn it on and try again.");
        path.flags = 1;
        path.source.mode = path.target.mode = NoMode;
        path.target.rotation = 1;
        path.target.scaling = 128;
        path.target.refreshNumerator = path.target.refreshDenominator = path.target.scanline = 0;
        return path;
    }

    static void UseFastestRate()
    {
        var size = (ushort)Marshal.SizeOf<DEVMODE>();
        var now = new DEVMODE { size = size };
        var mode = new DEVMODE { size = size };
        if (!EnumDisplaySettingsW(null, -1, ref now)) return;
        var best = now;
        for (var i = 0; EnumDisplaySettingsW(null, i, ref mode); i++)
            if (mode.width == now.width && mode.height == now.height && mode.bits == now.bits && mode.hertz > best.hertz) best = mode;
        if (best.hertz > now.hertz) _ = ChangeDisplaySettingsExW(null, ref best, 0, 1, 0);
    }

    static (PATH[] Paths, MODE[] Modes) Query(uint which)
    {
        const int bufferTooSmall = 122; // a screen was connected between the two calls
        for (var attempt = 0; ; attempt++)
        {
            var error = GetDisplayConfigBufferSizes(which, out var pathCount, out var modeCount);
            if (error == 0)
            {
                var (paths, modes) = (new PATH[pathCount], new MODE[modeCount]);
                error = QueryDisplayConfig(which, ref pathCount, paths, ref modeCount, modes, 0);
                if (error == 0) return (paths[..(int)pathCount], modes[..(int)modeCount]);
            }
            if (error != bufferTooSmall || attempt == 4) throw new InvalidOperationException($"Windows did not list the screens (error {error}).");
        }
    }

    static TARGETNAME NameOf(TARGET target)
    {
        var name = new TARGETNAME { type = 2, size = (uint)Marshal.SizeOf<TARGETNAME>(), adapter = target.adapter, id = target.id };
        _ = DisplayConfigGetDeviceInfo(ref name);
        return name;
    }

    static string Socket(uint technology) => technology switch
    {
        5 => "HDMI", 10 => "DisplayPort", 4 => "DVI", 11 or 0x80000000 => "Built in", _ => "Other",
    };

    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint low; public int high; }
    [StructLayout(LayoutKind.Sequential)] struct SOURCE { public LUID adapter; public uint id, mode, status; }
    [StructLayout(LayoutKind.Sequential)]
    struct TARGET { public LUID adapter; public uint id, mode, technology, rotation, scaling, refreshNumerator, refreshDenominator, scanline; public int available; public uint status; }
    [StructLayout(LayoutKind.Sequential)] struct PATH { public SOURCE source; public TARGET target; public uint flags; }
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    struct MODE { [FieldOffset(0)] public uint type; [FieldOffset(16)] public uint width; [FieldOffset(20)] public uint height; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TARGETNAME
    {
        public uint type, size;
        public LUID adapter;
        public uint id, flags, technology;
        public ushort maker, product;
        public uint connector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string path;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string device;
        public ushort spec, driver, size, extra;
        public uint fields;
        public int x, y;
        public uint orientation, fixedOutput;
        public short color, duplex, yResolution, trueType, collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string form;
        public ushort logPixels;
        public uint bits, width, height, flags, hertz, icmMethod, icmIntent, media, dither, reserved1, reserved2, panWidth, panHeight;
    }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [In, Out] PATH[] paths, ref uint modeCount, [In, Out] MODE[] modes, nint topology);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(uint pathCount, [In] PATH[]? paths, uint modeCount, [In] MODE[]? modes, uint flags);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TARGETNAME name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string? device, int index, ref DEVMODE mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string? device, ref DEVMODE mode, nint window, uint flags, nint parameter);
}
