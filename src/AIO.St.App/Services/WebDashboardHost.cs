using AIO.St.Core.Services;

namespace AIO.St.App.Services;

/// <summary>Owns the LAN web dashboard lifetime (Settings toggle + startup).</summary>
public static class WebDashboardHost
{
    private static ISensorService? _sensors;
    private static WebDashboardService? _service;

    public static int Port => AppSettings.WebDashPort;
    public static bool IsRunning => _service?.IsRunning == true;

    /// <summary>Called once from MainWindow when the sensor service exists.</summary>
    public static void Attach(ISensorService sensors)
    {
        _sensors = sensors;
        if (AppSettings.WebDashEnabled) Apply(true);
    }

    public static void Apply(bool enabled)
    {
        AppSettings.WebDashEnabled = enabled;
        if (enabled) EnsureStarted();
        else Stop();
    }

    private static void EnsureStarted()
    {
        try
        {
            if (_sensors is null || _service is { IsRunning: true }) return;
            var svc = new WebDashboardService(_sensors, Port);
            if (svc.Start()) _service = svc;
            else svc.Dispose();
        }
        catch { _service = null; }
    }

    private static void Stop()
    {
        try { _service?.Stop(); } catch { }
        _service = null;
    }
}
