using System.Management;

namespace Offhand.Win;

/// <summary>
/// Screen brightness. Desktop monitors use DDC/CI, laptop panels use WMI. Monitors are slow to answer,
/// so changes are applied on a worker that skips to the latest value.
/// </summary>
public sealed class BrightnessService : IDisposable
{
    readonly SemaphoreSlim _signal = new(0);
    readonly CancellationTokenSource _stop = new();
    readonly Lazy<Task> _worker;
    double _wanted = -1;
    double _known = -1;

    public BrightnessService() => _worker = new Lazy<Task>(() => Task.Run(Work));

    /// <summary>0 to 100, or null while unknown or when no monitor supports it.</summary>
    public double? Current { get { _ = _worker.Value; return _known < 0 ? null : _known; } }

    public double? Adjust(double percent) => Current is { } now ? Set(now + percent) : null;

    public double? Set(double percent)
    {
        if (Current is null) return null;
        _wanted = _known = Math.Clamp(Math.Round(percent), 0, 100);
        _signal.Release();
        return _known;
    }

    async Task Work()
    {
        _known = Read();
        while (!_stop.IsCancellationRequested)
        {
            try { await _signal.WaitAsync(_stop.Token); }
            catch (OperationCanceledException) { return; }
            while (_signal.CurrentCount > 0) await _signal.WaitAsync();
            try { Write(_wanted); }
            catch (Exception e) { Log.Write("Brightness: " + e.Message); }
        }
    }

    static double Read()
    {
        double value = -1;
        ForEachMonitor(m =>
        {
            if (value < 0 && Native.GetMonitorBrightness(m, out var min, out var current, out var max) && max > min)
                value = Math.Round((current - min) * 100.0 / (max - min));
        });
        if (value >= 0) return value;
        try
        {
            using var search = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (var o in search.Get()) return Convert.ToDouble(o["CurrentBrightness"]);
        }
        catch (ManagementException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        return -1;
    }

    static void Write(double percent)
    {
        ForEachMonitor(m =>
        {
            if (Native.GetMonitorBrightness(m, out var min, out _, out var max) && max > min)
                Native.SetMonitorBrightness(m, (uint)Math.Round(min + percent * (max - min) / 100));
        });
        try
        {
            using var search = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (var o in search.Get().Cast<ManagementObject>()) o.InvokeMethod("WmiSetBrightness", [1u, (byte)percent]);
        }
        catch (ManagementException) { } // no laptop panel
    }

    static void ForEachMonitor(Action<nint> use)
    {
        var monitors = new List<nint>();
        Native.EnumDisplayMonitors(0, 0, (monitor, _, _, _) => { monitors.Add(monitor); return true; }, 0);
        foreach (var monitor in monitors)
        {
            if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0) continue;
            var physical = new Native.PHYSICAL_MONITOR[count];
            if (!Native.GetPhysicalMonitorsFromHMONITOR(monitor, count, physical)) continue;
            foreach (var p in physical) use(p.Handle);
            Native.DestroyPhysicalMonitors(count, physical);
        }
    }

    public void Dispose() => _stop.Cancel();
}
