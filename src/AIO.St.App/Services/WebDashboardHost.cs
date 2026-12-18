using AIO.St.Core.Services;

namespace AIO.St.App.Services;

/// <summary>Owns the LAN web dashboard lifetime (Settings toggle + startup).</summary>
public static class WebDashboardHost
{
    private static ISensorService? _sensors;
    private static WebDashboardService? _service;

    public static int Port => AppSettings.WebDashPort;
    public static bool IsRunning => _service?.IsRunning == true;

    /// <summary>Primary LAN IPv4 address of this PC (empty when not found).</summary>
    public static string LocalIp => WebDashboardService.GetLocalIPv4();

    /// <summary>Dashboard URL for LAN access, with ?key=... appended when a token is set.</summary>
    public static string LocalUrl => BuildUrl(LocalIp, Port, AppSettings.WebDashToken);

    public static string BuildUrl(string? ip, int port, string? token)
    {
        var host = string.IsNullOrWhiteSpace(ip) ? "localhost" : ip!.Trim();
        var url = $"http://{host}:{port}/";
        if (!string.IsNullOrWhiteSpace(token))
            url += "?key=" + Uri.EscapeDataString(token!.Trim());
        return url;
    }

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

    /// <summary>Updates the access token on the running service (empty = open access).</summary>
    public static void SetToken(string? token)
    {
        var normalized = token?.Trim() ?? string.Empty;
        AppSettings.WebDashToken = normalized;
        if (_service is not null) _service.Token = normalized;
        if (AppSettings.WebDashEnabled) EnsureStarted();
    }

    private static void EnsureStarted()
    {
        try
        {
            if (_sensors is null || _service is { IsRunning: true }) return;
            var svc = new WebDashboardService(_sensors, Port, AppSettings.WebDashToken);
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
