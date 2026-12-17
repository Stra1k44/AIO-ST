using System.Windows;

namespace AIO.St.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try { _ = Services.AppPaths.LogDir; } catch { /* log folder next to the exe; failure falls back to Documents */ }
        DispatcherUnhandledException += (_, args) =>
        {
            // Keep the UI alive on unexpected errors from hardware/WMI calls.
            MessageBox.Show(args.Exception.Message, "AIO-ST", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
    }
}
