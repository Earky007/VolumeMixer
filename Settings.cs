using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using VolumeMixer.Audio;

namespace VolumeMixer;

/// <summary>Uložený stav hlasitostí, ztlumení a zařízení.</summary>
public class Profile : Notifier
{
    string _name = "Profil";
    string _hotkey = "Žádná";

    public static event Action? Changed;

    public string Name { get => _name; set { _name = value; Raise(); Changed?.Invoke(); } }
    public string Hotkey { get => _hotkey; set { _hotkey = value; Raise(); Changed?.Invoke(); } }

    public Dictionary<string, double> Volumes { get; set; } = new();
    public Dictionary<string, bool> Mutes { get; set; } = new();
    public Dictionary<string, string> Devices { get; set; } = new();
}

public class AppSettings : Notifier
{
    static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };
    static bool _loading;
    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VolumeMixer", "settings.json");

    bool _remember = true, _tray = true, _autostart, _meters = true,
         _setDefault = true, _hide = true, _hotkeys = true, _top;

    void Set(ref bool field, bool value, [CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value;
        Raise(name);
        Save();
    }

    // 1
    public bool RememberDevices { get => _remember; set => Set(ref _remember, value); }
    // 2
    public bool TrayEnabled { get => _tray; set => Set(ref _tray, value); }
    public bool StartWithWindows { get => _autostart; set => Set(ref _autostart, value); }
    // 3
    public bool ShowMeters { get => _meters; set => Set(ref _meters, value); }
    // 4
    public bool ShowSetDefault { get => _setDefault; set => Set(ref _setDefault, value); }
    // 5
    public bool HideApps { get => _hide; set => Set(ref _hide, value); }
    // 6
    public bool Hotkeys { get => _hotkeys; set => Set(ref _hotkeys, value); }
    // 7
    public bool AlwaysOnTop { get => _top; set => Set(ref _top, value); }

    public Dictionary<string, string> DeviceRules { get; set; } = new();
    public ObservableCollection<string> HiddenApps { get; set; } = new();
    public ObservableCollection<Profile> Profiles { get; set; } = new();

    public void Save()
    {
        if (_loading) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Opts));
        }
        catch { }
    }

    public static AppSettings Load()
    {
        _loading = true;
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { }
        finally { _loading = false; }
        return new AppSettings();
    }
}
