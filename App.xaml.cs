using System.IO;
using System.Threading;
using System.Windows;

namespace VolumeMixer;

public partial class App : Application
{
    Mutex? _mutex;
    EventWaitHandle? _showEvent;
    MainWindow? _main;
    DateTime _lastShown = DateTime.MinValue;

    static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VolumeMixer", "crash.log");

    public App()
    {
        // chyby se nesmí ztratit potichu (aplikace nemá konzoli)
        DispatcherUnhandledException += (_, args) =>
        {
            Log(args.Exception);
            if ((DateTime.Now - _lastShown).TotalSeconds > 30)
            {
                _lastShown = DateTime.Now;
                MessageBox.Show(
                    "Aplikace narazila na chybu:\n\n" + args.Exception.Message +
                    "\n\nPodrobnosti jsou v souboru:\n" + LogPath,
                    "Mixér hlasitosti", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            args.Handled = true;
            if (MainWindow == null || !MainWindow.IsLoaded) Shutdown();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) Log(ex);
        };
    }

    static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }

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
