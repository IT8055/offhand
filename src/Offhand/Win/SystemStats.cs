using System.Runtime.InteropServices;

namespace Offhand.Win;

/// <summary>Processor, memory and battery readings for the live buttons.</summary>
public sealed class SystemStats
{
    readonly object _gate = new();
    long _idle, _total, _at;
    double _cpu;

    public double Cpu
    {
        get
        {
            lock (_gate)
            {
                var now = Environment.TickCount64;
                if (now - _at < 900 || !Native.GetSystemTimes(out var idle, out var kernel, out var user)) return _cpu;
                var total = kernel + user; // kernel time includes idle time
                if (_total != 0 && total > _total) _cpu = Math.Clamp(1 - (double)(idle - _idle) / (total - _total), 0, 1);
                (_idle, _total, _at) = (idle, total, now);
                return _cpu;
            }
        }
    }

    public static double Memory
    {
        get
        {
            var status = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
            return Native.GlobalMemoryStatusEx(ref status) ? status.dwMemoryLoad / 100.0 : 0;
        }
    }

    /// <summary>Null on a PC without a battery.</summary>
    public static double? Battery
    {
        get
        {
            var power = System.Windows.Forms.SystemInformation.PowerStatus;
            return power.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery) || power.BatteryLifePercent > 1
                ? null : power.BatteryLifePercent;
        }
    }
}
