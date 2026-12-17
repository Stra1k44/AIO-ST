using System.Diagnostics;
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

        // Splash screen while the main window is being constructed.
        var splash = new SplashWindow();
        splash.Show();
        try { await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render); } catch { }

        // Let the splash animation run to the end (pulse line + progress bar, 4 s).
        // On a slow PC the window construction below simply takes longer — the splash stays
        // at 100 % until MainWindow is ready, then closes.
        const int SplashMs = 4000;
        var sw = Stopwatch.StartNew();
        int remain = SplashMs - (int)sw.ElapsedMilliseconds;
        if (remain > 0) await Task.Delay(remain);

        MainWindow main;
        try
        {
            main = new MainWindow();
        }
        catch
        {
            splash.Close();
            throw;
        }

        main.Show();
        splash.Close();
    }
}
