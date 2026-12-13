using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace VolumeMixer.Audio;

public sealed class AudioService
{
    readonly MMDeviceEnumerator _enum = new();
    readonly Dictionary<uint, (string Key, string Name)> _cache = new();

    public List<MMDevice> GetDevices(DataFlow flow)
        => _enum.EnumerateAudioEndPoints(flow, DeviceState.Active).ToList();

    public List<AppSnapshot> ScanApps(List<MMDevice> devices, bool capture)
    {
        var map = new Dictionary<string, AppSnapshot>();
        foreach (var dev in devices)
        {
            try
            {
                var sessions = dev.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var s = sessions[i];
                    if (s.State == AudioSessionState.AudioSessionStateExpired) continue;

                    string key, name;
                    uint pid = 0;
                    if (s.IsSystemSoundsSession)
                    {
                        if (capture) continue;
                        key = "system"; name = "Zvuky systému";
                    }
                    else
                    {
                        pid = s.GetProcessID;
                        if (pid == 0) continue;
                        (key, name) = Describe(pid);
                    }

                    if (!map.TryGetValue(key, out var snap))
                        map[key] = snap = new AppSnapshot(key, name, new(), new());
                    snap.Sessions.Add(s);
                    if (pid != 0 && !snap.Pids.Contains(pid)) snap.Pids.Add(pid);
                }
            }
            catch { /* zařízení se mohlo mezitím odpojit */ }
        }
        return map.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    (string Key, string Name) Describe(uint pid)
    {
        if (_cache.TryGetValue(pid, out var hit)) return hit;
        (string, string) result;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            string name = p.ProcessName;
            try
            {
                var desc = p.MainModule?.FileVersionInfo.FileDescription;
                if (!string.IsNullOrWhiteSpace(desc)) name = desc!;
            }
            catch { /* chráněné procesy */ }
            result = (p.ProcessName.ToLowerInvariant(), name);
        }
        catch
        {
            result = ($"pid{pid}", $"PID {pid}");
        }
        _cache[pid] = result;
        return result;
    }
}
