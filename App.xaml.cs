using System.Threading;
using System.Windows;

namespace VolumeMixer;

public partial class App : Application
{
    Mutex? _mutex;
    EventWaitHandle? _showEvent;
    MainWindow? _main;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // jen jedna instance; druhé spuštění otevře okno té první
        _mutex = new Mutex(true, "VolumeMixer.SingleInstance", out bool created);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "VolumeMixer.ShowEvent");
        if (!created)
        {
            _showEvent.Set();
            Shutdown();
            return;
        }

        var settings = AppSettings.Load();
        bool startHidden = e.Args.Contains("--tray") && settings.TrayEnabled;

        _main = new MainWindow(settings);
        MainWindow = _main;
        if (!startHidden) _main.Show();

        var waiter = new Thread(() =>
        {
            while (_showEvent.WaitOne())
                Dispatcher.BeginInvoke(new Action(() => _main?.ShowFromTray()));
        })
        { IsBackground = true };
        waiter.Start();
    }
}
