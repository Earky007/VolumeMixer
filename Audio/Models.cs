using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using NAudio.CoreAudioApi;

namespace VolumeMixer.Audio;

public abstract class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public record DeviceInfo(string? Id, string Name)
{
    public static readonly DeviceInfo Default = new(null, "Výchozí zařízení Windows");
}

public record AppSnapshot(string Key, string Name, List<uint> Pids, List<AudioSessionControl> Sessions, string? ExePath);

static class Meter
{
    /// <summary>Rychlý náběh, pomalý pokles; sqrt kvůli lepší čitelnosti tichých zvuků.</summary>
    public static double Smooth(double current, double peak)
    {
        double target = Math.Sqrt(Math.Clamp(peak, 0, 1));
        return target > current ? target : current * 0.85 + target * 0.15;
    }
}

/// <summary>Hlavní hlasitost jednoho zařízení (reproduktory / mikrofon).</summary>
public class DeviceEntry : Notifier
{
    MMDevice? _dev;
    bool _suppress;
    DateTime _lastEdit = DateTime.MinValue;
    double _volume, _level;
    bool _muted, _isDefault;

    public DeviceEntry(string id, string name, bool capture) { Id = id; Name = name; Capture = capture; }
    public string Id { get; }
    public string Name { get; }
    public bool Capture { get; }
    public string DeviceGlyph => Capture ? "\uE720" : "\uE7F5";
    public string Glyph => Capture ? "\uE720" : "\uE767";
    public string MutedGlyph => Capture ? "\uE720" : "\uE74F";

    public bool IsDefault
    {
        get => _isDefault;
        private set { if (_isDefault == value) return; _isDefault = value; Raise(); }
    }

    public double Level
    {
        get => _level;
        private set { if (Math.Abs(_level - value) < 0.002) return; _level = value; Raise(); }
    }

    public double Volume
    {
        get => _volume;
        set
        {
            if (Math.Abs(_volume - value) < 0.01) return;
            _volume = value; Raise();
            if (_suppress) return;
            _lastEdit = DateTime.UtcNow;
            try { _dev!.AudioEndpointVolume.MasterVolumeLevelScalar = (float)(value / 100); } catch { }
        }
    }

    public bool Muted
    {
        get => _muted;
        set
        {
            if (_muted == value) return;
            _muted = value; Raise();
            if (_suppress) return;
            _lastEdit = DateTime.UtcNow;
            try { _dev!.AudioEndpointVolume.Mute = value; } catch { }
        }
    }

    public void MakeDefault()
    {
        if (DefaultDevice.Set(Id)) IsDefault = true;
        else AudioPolicy.Report(DefaultDevice.LastError ?? "Nepodařilo se nastavit výchozí zařízení.");
    }

    public void UpdateLevel()
    {
        float peak = 0;
        try { peak = _dev!.AudioMeterInformation.MasterPeakValue; } catch { }
        Level = Meter.Smooth(_level, peak);
    }

    public void Update(MMDevice dev, bool isDefault)
    {
        _dev = dev;
        IsDefault = isDefault;
        if ((DateTime.UtcNow - _lastEdit).TotalSeconds < 2) return;
        _suppress = true;
        try
        {
            Volume = Math.Round(dev.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
            Muted = dev.AudioEndpointVolume.Mute;
        }
        catch { }
        finally { _suppress = false; }
    }
}

/// <summary>Jedna aplikace (všechny její procesy a relace dohromady).</summary>
public class AppEntry : Notifier
{
    /// <summary>Uživatel ručně vybral zařízení (kvůli ukládání pravidel).</summary>
    public static event Action<AppEntry, DeviceInfo>? DeviceChosen;

    bool _suppress, _initialized, _iconTried;
    DateTime _lastEdit = DateTime.MinValue;
    double _volume, _level;
    bool _muted;
    DeviceInfo? _selected;
    List<AudioSessionControl> _sessions = new();
    List<uint> _pids = new();

    public AppEntry(string key, bool capture) { Key = key; Capture = capture; }

    public string Key { get; }
    public bool Capture { get; }
    public string Glyph => Capture ? "\uE720" : "\uE767";
    public string MutedGlyph => Capture ? "\uE720" : "\uE74F";
    public ImageSource? AppIcon { get; private set; }
    public bool ShowSlider => !Capture;   // hlasitost záznamu pro jednotlivé aplikace Windows většinou ignoruje
    public string Name { get; private set; } = "";
    public bool CanChooseDevice { get; private set; }
    public List<DeviceInfo>? Devices { get; private set; }

    public double Level
    {
        get => _level;
        private set { if (Math.Abs(_level - value) < 0.002) return; _level = value; Raise(); }
    }

    public double Volume
    {
        get => _volume;
        set
        {
            if (Math.Abs(_volume - value) < 0.01) return;
            _volume = value; Raise();
            if (_suppress) return;
            _lastEdit = DateTime.UtcNow;
            foreach (var s in _sessions)
                try { s.SimpleAudioVolume.Volume = (float)(value / 100); } catch { }
        }
    }

    public bool Muted
    {
        get => _muted;
        set
        {
            if (_muted == value) return;
            _muted = value; Raise();
            if (_suppress) return;
            _lastEdit = DateTime.UtcNow;
            foreach (var s in _sessions)
                try { s.SimpleAudioVolume.Mute = value; } catch { }
        }
    }

    public DeviceInfo? SelectedDevice
    {
        get => _selected;
        set
        {
            if (value == null) return;               // ComboBox při výměně seznamu posílá null
            _selected = value; Raise();
            if (_suppress) return;
            bool any = false;
            foreach (var pid in _pids)
                any |= AudioPolicy.SetDevice(pid, Capture, value.Id);
            if (!any && _pids.Count > 0) AudioPolicy.ReportError();
            DeviceChosen?.Invoke(this, value);
        }
    }

    public void UpdateLevel()
    {
        float peak = 0;
        foreach (var s in _sessions)
            try { peak = Math.Max(peak, s.AudioMeterInformation.MasterPeakValue); } catch { }
        Level = Meter.Smooth(_level, peak);
    }

    public void Update(AppSnapshot snap, List<DeviceInfo> devices)
    {
        _sessions = snap.Sessions;
        _pids = snap.Pids;
        _suppress = true;
        try
        {
            if (Name != snap.Name) { Name = snap.Name; Raise(nameof(Name)); }
            if (!_iconTried && snap.ExePath != null)
            {
                _iconTried = true;
                AppIcon = IconLoader.Load(snap.ExePath);
                Raise(nameof(AppIcon));
            }

            bool can = _pids.Count > 0;
            if (CanChooseDevice != can) { CanChooseDevice = can; Raise(nameof(CanChooseDevice)); }

            if ((DateTime.UtcNow - _lastEdit).TotalSeconds > 2)
            {
                try
                {
                    Volume = Math.Round(_sessions.Average(s => s.SimpleAudioVolume.Volume) * 100);
                    Muted = _sessions.All(s => s.SimpleAudioVolume.Mute);
                }
                catch { }
            }

            var list = new List<DeviceInfo> { DeviceInfo.Default };
            list.AddRange(devices);
            if (Devices == null || !Devices.Select(d => d.Id).SequenceEqual(list.Select(d => d.Id)))
            {
                var keep = _selected?.Id;
                Devices = list; Raise(nameof(Devices));
                _selected = list.FirstOrDefault(d => d.Id == keep) ?? list[0];
                Raise(nameof(SelectedDevice));
            }

            if (!_initialized && can)
            {
                _initialized = true;
                var cur = AudioPolicy.GetDevice(_pids[0], Capture);
                if (!string.IsNullOrEmpty(cur))
                {
                    var m = list.FirstOrDefault(d => d.Id != null &&
                        cur.Contains(d.Id, StringComparison.OrdinalIgnoreCase));
                    if (m != null) { _selected = m; Raise(nameof(SelectedDevice)); }
                }
            }
        }
        finally { _suppress = false; }
    }
}
