using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using System.Runtime.InteropServices;

namespace Offhand.Win;

public sealed record Level(double Volume, bool Muted);
public sealed record AudioApp(string Key, string Name, string? Path, Level Level);
public sealed record SoundDevice(string Id, string Name, bool InUse);

/// <summary>Volume and mute for the speakers, the microphone and each program that plays sound.</summary>
public sealed class AudioService : IDisposable
{
    readonly object _gate = new();
    readonly MMDeviceEnumerator _devices = new();

    // Listing devices is slow, so it has its own connection and never holds up a volume change.
    readonly object _listGate = new();
    readonly MMDeviceEnumerator _listed = new();
    readonly Dictionary<string, string> _names = [];

    /// <summary>
    /// Reads a level. The target is "master", "mic", "system" (Windows sounds) or an executable name.
    /// Returns null when there is no such device or the program has no sound open.
    /// </summary>
    public Level? Get(string target) => WithTarget(target, c => new Level(c.Volume, c.Muted));

    public Level? Set(string target, double volume) => WithTarget(target, c =>
    {
        c.Volume = Math.Clamp(volume, 0, 1);
        if (volume > 0 && c.Muted) c.Muted = false;
        return new Level(c.Volume, c.Muted);
    });

    /// <summary>Moves by whole percent so repeated steps do not drift.</summary>
    public Level? Adjust(string target, double percent) => WithTarget(target, c =>
    {
        c.Volume = Math.Clamp(Math.Round(c.Volume * 100 + percent) / 100, 0, 1);
        if (percent > 0 && c.Muted) c.Muted = false;
        return new Level(c.Volume, c.Muted);
    });

    public Level? ToggleMute(string target) => WithTarget(target, c =>
    {
        c.Muted = !c.Muted;
        return new Level(c.Volume, c.Muted);
    });

    /// <summary>Programs that have an audio session, one entry per executable.</summary>
    public List<AudioApp> Apps()
    {
        lock (_gate)
        {
            var apps = new Dictionary<string, AudioApp>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var device = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                ForEachSession(device, (session, key, path) =>
                {
                    if (apps.ContainsKey(key)) return;
                    var volume = session.SimpleAudioVolume;
                    apps[key] = new AudioApp(key, NameOf(key, path), path, new Level(volume.Volume, volume.Mute));
                });
            }
            catch (COMException) { }
            return apps.Values.OrderBy(a => a.Key == "system" ? 1 : 0).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    /// <summary>The speakers and headphones, or the microphones, that are connected.</summary>
    public List<SoundDevice> Devices(bool input)
    {
        lock (_listGate)
        {
            var flow = input ? DataFlow.Capture : DataFlow.Render;
            string? now = null;
            if (_listed.HasDefaultAudioEndpoint(flow, Role.Multimedia))
                using (var used = _listed.GetDefaultAudioEndpoint(flow, Role.Multimedia)) now = used.ID;
            var list = new List<SoundDevice>();
            foreach (var device in _listed.EnumerateAudioEndPoints(flow, DeviceState.Active))
                using (device)
                {
                    // Asking for the name is the slow part. A renamed device shows its new name after a restart.
                    if (!_names.TryGetValue(device.ID, out var name)) _names[device.ID] = name = device.FriendlyName;
                    list.Add(new SoundDevice(device.ID, name, device.ID == now));
                }
            return list;
        }
    }

    /// <summary>Makes a device the one Windows uses, for programs and for calls.</summary>
    public void UseDevice(string id)
    {
        lock (_listGate)
        {
            var policy = (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"), true)!)!;
            try
            {
                for (uint role = 0; role < 3; role++) Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
            }
            finally { Marshal.ReleaseComObject(policy); }
        }
    }

    /// <summary>The part of Windows behind its own list of sound devices. Only the last function is used.</summary>
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void Unused1(); void Unused2(); void Unused3(); void Unused4(); void Unused5();
        void Unused6(); void Unused7(); void Unused8(); void Unused9(); void Unused10();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, uint role);
    }

    static string NameOf(string key, string? path)
    {
        if (key == "system") return "Windows sounds";
        if (path is not null)
            try
            {
                var description = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(description) && description.Length <= 28) return description;
            }
            catch (IOException) { }
        var name = Path.GetFileNameWithoutExtension(key);
        return name.Length == 0 ? key : char.ToUpper(name[0]) + name[1..];
    }

    static void ForEachSession(MMDevice device, Action<AudioSessionControl, string, string?> visit)
    {
        using var manager = device.AudioSessionManager;
        manager.RefreshSessions();
        var sessions = manager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            using var session = sessions[i];
            try
            {
                if (session.State == AudioSessionState.AudioSessionStateExpired) continue;
                if (session.IsSystemSoundsSession) { visit(session, "system", null); continue; }
                var path = Native.Describe(session.GetProcessID).Path;
                if (path is not null) visit(session, Path.GetFileName(path).ToLowerInvariant(), path);
            }
            catch (COMException) { } // the program closed while we were reading
        }
    }

    interface IControl { double Volume { get; set; } bool Muted { get; set; } }

    sealed class Endpoint(AudioEndpointVolume volume) : IControl
    {
        public double Volume { get => Math.Round(volume.MasterVolumeLevelScalar, 4); set => volume.MasterVolumeLevelScalar = (float)value; }
        public bool Muted { get => volume.Mute; set => volume.Mute = value; }
    }

    sealed class Sessions(List<SimpleAudioVolume> volumes) : IControl
    {
        public double Volume { get => Math.Round(volumes[0].Volume, 4); set => volumes.ForEach(v => v.Volume = (float)value); }
        public bool Muted { get => volumes[0].Mute; set => volumes.ForEach(v => v.Mute = value); }
    }

    Level? WithTarget(string target, Func<IControl, Level> use)
    {
        lock (_gate)
        {
            try
            {
                if (target is "master" or "mic")
                {
                    using var device = _devices.GetDefaultAudioEndpoint(target == "mic" ? DataFlow.Capture : DataFlow.Render,
                        target == "mic" ? Role.Communications : Role.Multimedia);
                    return use(new Endpoint(device.AudioEndpointVolume));
                }
                using var output = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                Level? result = null;
                // A browser can own several sessions. They move together.
                ForEachSession(output, (session, key, _) =>
                {
                    if (!key.Equals(target, StringComparison.OrdinalIgnoreCase)) return;
                    var control = new Sessions([session.SimpleAudioVolume]);
                    if (result is { } first)
                    {
                        if (Math.Abs(control.Volume - first.Volume) > 0.001) control.Volume = first.Volume;
                        if (control.Muted != first.Muted) control.Muted = first.Muted;
                    }
                    else result = use(control);
                });
                return result;
            }
            catch (COMException) { return null; } // no such device
        }
    }

    public void Dispose()
    {
        lock (_gate) _devices.Dispose();
        lock (_listGate) _listed.Dispose();
    }
}
