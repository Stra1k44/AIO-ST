using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AIO.St.App.Views;

namespace AIO.St.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try { _ = Services.AppPaths.LogDir; } catch { /* log folder next to the exe; failure falls back to Documents */ }
        DispatcherUnhandledException += (_, args) =>
        {
            // Keep the UI alive on unexpected errors from hardware/WMI calls.
            MessageBox.Show(args.Exception.Message, "AIO-ST", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        // --tray: autostart mode — no splash, window starts hidden in the tray.
        bool tray = e.Args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        SplashWindow? splash = null;
        if (!tray)
        {
            // Splash screen while the main window is being constructed.
            splash = new SplashWindow();
            splash.Show();
            try { await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render); } catch { }

            // The splash animation runs ~3 s + soft fade; on a slow PC the splash simply stays
            // until MainWindow is ready, then closes.
            const int SplashMs = 3800;
            var sw = Stopwatch.StartNew();
            int remain = SplashMs - (int)sw.ElapsedMilliseconds;
            if (remain > 0) await Task.Delay(remain);
        }

        MainWindow main;
        try
        {
            main = new MainWindow();
        }
        catch
        {
            splash?.Close();
            throw;
        }

        if (tray)
        {
            main.ShowInTaskbar = false;
            main.Show();
            main.Hide();
        }
        else
        {
            main.Show();
            splash?.Close();
        }
    }
}
