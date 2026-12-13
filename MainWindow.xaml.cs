using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using VolumeMixer.Audio;

namespace VolumeMixer;

public partial class MainWindow : Window
{
    readonly AudioService _audio = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };

    public ObservableCollection<DeviceEntry> OutDevices { get; } = new();
    public ObservableCollection<AppEntry> OutApps { get; } = new();
    public ObservableCollection<DeviceEntry> InDevices { get; } = new();
    public ObservableCollection<AppEntry> InApps { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        var statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        statusTimer.Tick += (_, _) => { StatusBar.Visibility = Visibility.Collapsed; statusTimer.Stop(); };
        AudioPolicy.Failed += msg =>
        {
            StatusText.Text = msg;
            StatusBar.Visibility = Visibility.Visible;
            statusTimer.Stop();
            statusTimer.Start();
        };
        _timer.Tick += (_, _) => Refresh();
        Refresh();
        _timer.Start();
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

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

    void Refresh()
    {
        try
        {
            Sync(DataFlow.Render, OutDevices, OutApps);
            Sync(DataFlow.Capture, InDevices, InApps);
        }
        catch (Exception ex)
        {
            Title = "Mixér hlasitosti – chyba: " + ex.Message;
        }
    }

    void Sync(DataFlow flow, ObservableCollection<DeviceEntry> devTarget, ObservableCollection<AppEntry> appTarget)
    {
        bool capture = flow == DataFlow.Capture;
        var devs = _audio.GetDevices(flow);
        var infos = devs.Select(d => new DeviceInfo(d.ID, d.FriendlyName)).ToList();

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
            e.Update(d);
        }

        // aplikace
        var snaps = _audio.ScanApps(devs, capture);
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
}
