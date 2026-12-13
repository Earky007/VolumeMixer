using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using VolumeMixer.Audio;

namespace VolumeMixer;

public partial class MainWindow : Window
{
    // ---- Win32 ----
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    const int WM_HOTKEY = 0x0312;
    const int MicMuteId = 99;

    readonly AudioService _audio = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    readonly DispatcherTimer _meterTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly HashSet<(bool Capture, uint Pid)> _applied = new();
    readonly Dictionary<int, Profile> _hotkeyProfiles = new();
    readonly List<int> _registered = new();
    readonly TrayService _tray;
    bool _exiting;

    public AppSettings Settings { get; }
    public string AppVersion { get; } =
        "V" + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.Major ?? 0);
    public List<string> HotkeyChoices { get; } = new() { "Žádná" };

    public ObservableCollection<DeviceEntry> OutDevices { get; } = new();
    public ObservableCollection<AppEntry> OutApps { get; } = new();
    public ObservableCollection<DeviceEntry> InDevices { get; } = new();
    public ObservableCollection<AppEntry> InApps { get; } = new();

    public MainWindow(AppSettings settings)
    {
        Settings = settings;
        for (int i = 1; i <= 9; i++) HotkeyChoices.Add($"Ctrl+Alt+{i}");

        InitializeComponent();
        DataContext = this;
        Title = $"Mixér hlasitosti {AppVersion}";
        Topmost = Settings.AlwaysOnTop;

        // červený pruh s chybami
        var statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        statusTimer.Tick += (_, _) => { StatusBar.Visibility = Visibility.Collapsed; statusTimer.Stop(); };
        AudioPolicy.Failed += msg =>
        {
            StatusText.Text = msg;
            StatusBar.Visibility = Visibility.Visible;
            statusTimer.Stop();
            statusTimer.Start();
        };

        AppEntry.DeviceChosen += OnDeviceChosen;
        Settings.PropertyChanged += (_, e) => ApplySetting(e.PropertyName);
        Settings.HiddenApps.CollectionChanged += (_, _) => Settings.Save();
        Settings.Profiles.CollectionChanged += (_, _) => { Settings.Save(); RegisterHotkeys(); };
        Profile.Changed += () => { Settings.Save(); RegisterHotkeys(); };
        Application.Current.SessionEnding += (_, _) => _exiting = true;

        _tray = new TrayService(
            () => Settings.Hotkeys ? Settings.Profiles.ToList() : new List<Profile>(),
            ApplyProfile, ShowFromTray, ExitApp);
        _tray.Visible = Settings.TrayEnabled;
        if (Settings.StartWithWindows) SetAutostart(true);   // obnoví cestu, kdyby se .exe přesunul

        // HWND hned (kvůli klávesovým zkratkám i když okno ještě nebylo zobrazeno)
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        RegisterHotkeys();

        _timer.Tick += (_, _) => Refresh();
        _meterTimer.Tick += (_, _) => UpdateMeters();
        IsVisibleChanged += (_, _) =>
        {
            _timer.Interval = TimeSpan.FromSeconds(IsVisible ? 1.5 : 4);
            UpdateMeterTimer();
        };

        Refresh();
        _timer.Start();
        UpdateMeterTimer();
    }

    // ===================== okno / tray =====================

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            int on = 1;   // tmavý titulek okna (Windows 10 20H1+ / 11)
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref on, sizeof(int));
        }
        catch { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting && Settings.TrayEnabled)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        CleanUp();
    }

    void CleanUp()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero)
            foreach (var id in _registered) UnregisterHotKey(h, id);
        _registered.Clear();
        _tray.Dispose();
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;                       // vynutí zobrazení nad ostatními
        Topmost = Settings.AlwaysOnTop;
    }

    public void ExitApp()
    {
        _exiting = true;
        CleanUp();
        Application.Current.Shutdown();
    }

    // ===================== nastavení =====================

    void ApplySetting(string? name)
    {
        switch (name)
        {
            case nameof(AppSettings.TrayEnabled):
                _tray.Visible = Settings.TrayEnabled;
                if (!Settings.TrayEnabled && !IsVisible) ShowFromTray();   // ať se okno neztratí
                break;
            case nameof(AppSettings.StartWithWindows):
                SetAutostart(Settings.StartWithWindows);
                break;
            case nameof(AppSettings.AlwaysOnTop):
                Topmost = Settings.AlwaysOnTop;
                break;
            case nameof(AppSettings.ShowMeters):
                UpdateMeterTimer();
                break;
            case nameof(AppSettings.Hotkeys):
                RegisterHotkeys();
                break;
        }
    }

    static void SetAutostart(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key == null) return;
            if (on) key.SetValue("VolumeMixer", $"\"{Environment.ProcessPath}\" --tray");
            else key.DeleteValue("VolumeMixer", throwOnMissingValue: false);
        }
        catch { }
    }

    // ===================== klávesové zkratky =====================

    static uint ParseHotkey(string? s)
        => s is { Length: 10 } && s.StartsWith("Ctrl+Alt+") && char.IsDigit(s[9])
            ? (uint)(0x30 + (s[9] - '0')) : 0;

    void RegisterHotkeys()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;

        foreach (var id in _registered) UnregisterHotKey(h, id);
        _registered.Clear();
        _hotkeyProfiles.Clear();
        if (!Settings.Hotkeys) return;

        const uint mods = 0x0001 | 0x0002 | 0x4000;   // Alt | Ctrl | NoRepeat
        if (RegisterHotKey(h, MicMuteId, mods, 0x4D))  // Ctrl+Alt+M
            _registered.Add(MicMuteId);

        int next = 100;
        foreach (var p in Settings.Profiles)
        {
            next++;
            uint vk = ParseHotkey(p.Hotkey);
            if (vk == 0) continue;
            if (RegisterHotKey(h, next, mods, vk))
            {
                _registered.Add(next);
                _hotkeyProfiles[next] = p;
            }
        }
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == MicMuteId) ToggleMics();
            else if (_hotkeyProfiles.TryGetValue(id, out var p)) ApplyProfile(p);
            handled = true;
        }
        return IntPtr.Zero;
    }

    void ToggleMics()
    {
        if (InDevices.Count == 0) return;
        bool mute = InDevices.Any(d => !d.Muted);
        foreach (var d in InDevices) d.Muted = mute;
        _tray.Notify(mute ? "Mikrofony ztlumeny" : "Mikrofony zapnuty");
    }

    // ===================== profily =====================

    Profile CaptureProfile(string name)
    {
        var p = new Profile { Name = name };
        foreach (var e in OutApps.Concat(InApps))
        {
            string k = RuleKey(e.Capture, e.Key);
            p.Volumes[k] = e.Volume;
            p.Mutes[k] = e.Muted;
            p.Devices[k] = e.SelectedDevice?.Id ?? "";
        }
        foreach (var d in OutDevices.Concat(InDevices))
        {
            string k = "dev:" + d.Id;
            p.Volumes[k] = d.Volume;
            p.Mutes[k] = d.Muted;
        }
        return p;
    }

    void ApplyProfile(Profile p)
    {
        foreach (var e in OutApps.Concat(InApps))
        {
            string k = RuleKey(e.Capture, e.Key);
            if (!e.Capture && p.Volumes.TryGetValue(k, out var v)) e.Volume = v;
            if (p.Mutes.TryGetValue(k, out var m)) e.Muted = m;
            if (p.Devices.TryGetValue(k, out var did))
            {
                var target = e.Devices?.FirstOrDefault(x => (x.Id ?? "") == did);
                if (target != null) e.SelectedDevice = target;
            }
        }
        foreach (var d in OutDevices.Concat(InDevices))
        {
            string k = "dev:" + d.Id;
            if (p.Volumes.TryGetValue(k, out var v)) d.Volume = v;
            if (p.Mutes.TryGetValue(k, out var m)) d.Muted = m;
        }
        _tray.Notify($"Profil „{p.Name}“ použit");
    }

    void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = NewProfileBox.Text.Trim();
        if (name.Length == 0) name = $"Profil {Settings.Profiles.Count + 1}";
        Settings.Profiles.Add(CaptureProfile(name));
        NewProfileBox.Clear();
    }

    void ApplyProfile_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Profile p) ApplyProfile(p);
    }

    void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Profile p) Settings.Profiles.Remove(p);
    }

    // ===================== ostatní tlačítka =====================

    void SetDefault_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is DeviceEntry d) d.MakeDefault();
    }

    void HideApp_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is AppEntry a)
        {
            if (!Settings.HiddenApps.Contains(a.Key)) Settings.HiddenApps.Add(a.Key);
            (a.Capture ? InApps : OutApps).Remove(a);
        }
    }

    void Unhide_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is string key) Settings.HiddenApps.Remove(key);
    }

    // ===================== pravidla zařízení =====================

    static string RuleKey(bool capture, string key) => (capture ? "in:" : "out:") + key;

    void OnDeviceChosen(AppEntry app, DeviceInfo device)
    {
        if (!Settings.RememberDevices) return;
        string k = RuleKey(app.Capture, app.Key);
        if (device.Id == null) Settings.DeviceRules.Remove(k);
        else Settings.DeviceRules[k] = device.Id;
        Settings.Save();
    }

    void ApplyRules(List<AppSnapshot> snaps, bool capture, List<MMDevice> devs)
    {
        var present = new HashSet<uint>();
        foreach (var s in snaps)
        {
            foreach (var pid in s.Pids) present.Add(pid);
            if (!Settings.DeviceRules.TryGetValue(RuleKey(capture, s.Key), out var devId)) continue;
            if (devs.All(d => d.ID != devId)) continue;       // zařízení není připojené
            foreach (var pid in s.Pids)
                if (_applied.Add((capture, pid)))
                    AudioPolicy.SetDevice(pid, capture, devId);
        }
        _applied.RemoveWhere(x => x.Capture == capture && !present.Contains(x.Pid));
    }

    // ===================== obnovování seznamů =====================

    void Refresh()
    {
        try
        {
            Sync(DataFlow.Render, OutDevices, OutApps);
            Sync(DataFlow.Capture, InDevices, InApps);
        }
        catch (Exception ex)
        {
            Title = $"Mixér hlasitosti {AppVersion} – chyba: " + ex.Message;
        }
    }

    void Sync(DataFlow flow, ObservableCollection<DeviceEntry> devTarget, ObservableCollection<AppEntry> appTarget)
    {
        bool capture = flow == DataFlow.Capture;
        var devs = _audio.GetDevices(flow);
        var infos = devs.Select(d => new DeviceInfo(d.ID, d.FriendlyName)).ToList();
        var defaultId = _audio.GetDefaultId(flow);

        // zařízení
        foreach (var gone in devTarget.Where(e => devs.All(d => d.ID != e.Id)).ToList())
            devTarget.Remove(gone);
        foreach (var d in devs)
        {
            var e = devTarget.FirstOrDefault(x => x.Id == d.ID);
            if (e == null)
            {
                e = new DeviceEntry(d.ID, d.FriendlyName, capture);
                devTarget.Add(e);
            }
            e.Update(d, d.ID == defaultId);
        }

        // aplikace
        var all = _audio.ScanApps(devs, capture);
        if (Settings.RememberDevices) ApplyRules(all, capture, devs);

        var snaps = Settings.HideApps
            ? all.Where(s => !Settings.HiddenApps.Contains(s.Key)).ToList()
            : all;

        foreach (var gone in appTarget.Where(e => snaps.All(s => s.Key != e.Key)).ToList())
            appTarget.Remove(gone);
        foreach (var s in snaps)
        {
            var e = appTarget.FirstOrDefault(x => x.Key == s.Key);
            if (e == null)
            {
                e = new AppEntry(s.Key, capture);
                appTarget.Add(e);
            }
            e.Update(s, infos);
        }
    }

    // ===================== ukazatele hlasitosti =====================

    void UpdateMeterTimer()
    {
        bool on = IsVisible && Settings.ShowMeters;
        if (on && !_meterTimer.IsEnabled) _meterTimer.Start();
        else if (!on && _meterTimer.IsEnabled) _meterTimer.Stop();
    }

    void UpdateMeters()
    {
        if (!IsVisible || !Settings.ShowMeters) return;
        if (TabOut.IsChecked == true)
        {
            foreach (var a in OutApps) a.UpdateLevel();
            foreach (var d in OutDevices) d.UpdateLevel();
        }
        else if (TabIn.IsChecked == true)
        {
            foreach (var a in InApps) a.UpdateLevel();
            foreach (var d in InDevices) d.UpdateLevel();
        }
    }
}
