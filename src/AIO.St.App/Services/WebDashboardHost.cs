using System.Diagnostics;
using System.Security.Principal;
using AIO.St.Core.Services;

namespace AIO.St.App.Services;

/// <summary>Owns the LAN web dashboard lifetime (Settings toggle + startup) and its Windows Firewall rule.</summary>
public static class WebDashboardHost
{
    private static ISensorService? _sensors;
    private static WebDashboardService? _service;
    private static bool? _isAdmin;
    private static bool _firewallRuleAdded;

    /// <summary>Name of the inbound Windows Firewall rule for the dashboard port.</summary>
    public const string FirewallRuleName = "AIO-ST Web Dashboard";

    public static int Port => AppSettings.WebDashPort;
    public static bool IsRunning => _service?.IsRunning == true;

    /// <summary>True when the current process runs elevated (needed for http://+ and the firewall rule).</summary>
    public static bool IsAdministrator
    {
        get
        {
            if (_isAdmin.HasValue) return _isAdmin.Value;
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                _isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { _isAdmin = false; }
            return _isAdmin.Value;
        }
    }

    /// <summary>True when this session added the inbound firewall rule for the dashboard port.</summary>
    public static bool FirewallRuleAdded => _firewallRuleAdded;

    /// <summary>Primary LAN IPv4 address of this PC (empty when not found).</summary>
    public static string LocalIp => WebDashboardService.GetLocalIPv4();

    /// <summary>All usable LAN IPv4 addresses, best first (virtual adapters excluded).</summary>
    public static IReadOnlyList<string> LocalIps => WebDashboardService.GetLocalIPv4s();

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
            if (svc.Start())
            {
                _service = svc;
                EnsureFirewallRule();
            }
            else
            {
                svc.Dispose();
            }
        }
        catch { _service = null; }
    }

    private static void Stop()
    {
        try { _service?.Stop(); } catch { }
        _service = null;
        RemoveFirewallRule();
    }

    /// <summary>
    /// Adds the inbound rule for TCP 8099 when running as administrator
    /// (<c>netsh advfirewall firewall add rule name="AIO-ST Web Dashboard" dir=in action=allow protocol=TCP localport=8099</c>).
    /// Without admin rights this is a no-op (the UI shows a hint instead).
    /// </summary>
    private static void EnsureFirewallRule()
    {
        if (!IsAdministrator) return;
        try
        {
            // Replace a stale rule from a previous session, then add a fresh one.
            TryRunNetsh($"advfirewall firewall delete rule name=\"{FirewallRuleName}\"");
            var ok = TryRunNetsh(
                $"advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=in action=allow protocol=TCP localport={Port}");
            _firewallRuleAdded = ok;
        }
        catch { _firewallRuleAdded = false; }
    }

    /// <summary>Removes the inbound rule added by <see cref="EnsureFirewallRule"/> when the dashboard is stopped.</summary>
    private static void RemoveFirewallRule()
    {
        if (!_firewallRuleAdded) return;
        try
        {
            TryRunNetsh($"advfirewall firewall delete rule name=\"{FirewallRuleName}\"");
        }
        catch { /* rule may already be gone */ }
        _firewallRuleAdded = false;
    }

    private static bool TryRunNetsh(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p is null) return false;
            // Drain pipes so the child cannot block on a full buffer.
            _ = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(5000))
            {
                try { p.Kill(true); } catch { }
                return false;
            }
            return p.ExitCode == 0;
        }
        catch { return false; }
    }
}
