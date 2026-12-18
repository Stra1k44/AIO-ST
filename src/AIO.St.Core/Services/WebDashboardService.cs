using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AIO.St.Core.Services;

/// <summary>
/// Access control for the LAN web dashboard.
/// Empty token = open access (old behaviour). Non-empty token = "/" and "/api/sensors"
/// require ?key=TOKEN or the aiost_key cookie, otherwise 403.
/// </summary>
public static class WebDashboardAuth
{
    public const string CookieName = "aiost_key";
    public const string QueryParam = "key";

    /// <summary>Paths that require the access key when a token is set.</summary>
    public static bool IsProtectedPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        var p = path!.TrimEnd('/');
        if (p.Length == 0) p = "/";
        return string.Equals(p, "/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, "/index.html", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, "/api/sensors", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when the request may proceed. Open when <paramref name="token"/> is empty;
    /// otherwise requires the key in the query string (?key=...) or in the cookie header.
    /// </summary>
    public static bool IsAuthorized(string? path, string? query, string? token, string? cookie = null)
    {
        var expected = token?.Trim() ?? string.Empty;
        if (expected.Length == 0) return true;
        if (!IsProtectedPath(path)) return true;
        if (KeyMatches(ExtractQueryKey(query), expected)) return true;
        if (KeyMatches(ExtractCookie(cookie), expected)) return true;
        return false;
    }

    /// <summary>Extracts the "key" query parameter (with or without a leading '?'), URL-decoded.</summary>
    public static string? ExtractQueryKey(string? query)
    {
        if (string.IsNullOrEmpty(query)) return null;
        var q = query!;
        if (q.StartsWith('?')) q = q[1..];
        foreach (var part in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var name = WebUtility.UrlDecode(part[..eq]);
            if (!string.Equals(name, QueryParam, StringComparison.OrdinalIgnoreCase)) continue;
            return WebUtility.UrlDecode(part[(eq + 1)..]);
        }
        return null;
    }

    /// <summary>Extracts a cookie value from a Cookie request header.</summary>
    public static string? ExtractCookie(string? cookieHeader, string name = CookieName)
    {
        if (string.IsNullOrEmpty(cookieHeader)) return null;
        foreach (var part in cookieHeader!.Split(';'))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var n = part[..eq].Trim();
            if (!string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) continue;
            var v = part[(eq + 1)..].Trim();
            try { return Uri.UnescapeDataString(v); } catch { return v; }
        }
        return null;
    }

    /// <summary>Constant-time comparison of a supplied key with the expected token.</summary>
    public static bool KeyMatches(string? provided, string? token)
    {
        var expected = token?.Trim() ?? string.Empty;
        if (expected.Length == 0) return true;
        if (string.IsNullOrEmpty(provided)) return false;
        var a = Encoding.UTF8.GetBytes(provided!);
        var b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>True when the query carries a valid key (used to set the auth cookie).</summary>
    public static bool HasValidQueryKey(string? query, string? token) =>
        KeyMatches(ExtractQueryKey(query), token);

    /// <summary>Set-Cookie value that remembers the key for the HTML page's fetch() polling.</summary>
    public static string BuildCookieHeader(string token) =>
        $"{CookieName}={Uri.EscapeDataString(token.Trim())}; Path=/; Max-Age=86400; SameSite=Lax";
}

/// <summary>
/// Small LAN web dashboard (AIDA64 RemoteSensor-style):
///   GET /            — dark HTML page with live sensors (auto-refresh every 2 s)
///   GET /api/sensors — JSON { time, ip, ips, count, sensors: [{ hw, name, kind, value, unit, min, max }] }
/// Optional token protection via WebDashboardAuth (key query param or cookie).
/// Listens on http://+:{port}/ (needs admin/urlacl — the app runs elevated);
/// falls back to http://localhost:{port}/ when the wildcard prefix is not permitted.
/// </summary>
public sealed class WebDashboardService : IDisposable
{
    private readonly ISensorService _sensors;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private volatile string _token = string.Empty;

    public int Port { get; }
    public bool IsRunning => _listener?.IsListening == true;

    /// <summary>Access token; empty = open access.</summary>
    public string Token
    {
        get => _token;
        set => _token = value?.Trim() ?? string.Empty;
    }

    public WebDashboardService(ISensorService sensors, int port, string? token = null)
    {
        _sensors = sensors;
        Port = port;
        _token = token?.Trim() ?? string.Empty;
    }

    public bool Start()
    {
        try
        {
            if (IsRunning) return true;

            HttpListener? listener = null;
            foreach (var prefix in new[] { "http://+:" + Port + "/", "http://localhost:" + Port + "/" })
            {
                try
                {
                    var l = new HttpListener();
                    l.Prefixes.Add(prefix);
                    l.Start();
                    listener = l;
                    break;
                }
                catch
                {
                    // try next prefix (e.g. no admin rights -> localhost fallback)
                }
            }
            if (listener is null) return false;
            _listener = listener;

            var cts = new CancellationTokenSource();
            _cts = cts;
            _ = Task.Run(() => AcceptLoopAsync(listener, cts.Token));
            return true;
        }
        catch
        {
            try { _listener?.Close(); } catch { }
            _listener = null;
            return false;
        }
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
        _listener = null;
    }

    public void Dispose() => Stop();

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync().ConfigureAwait(false); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(ctx), CancellationToken.None);
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            var query = ctx.Request.Url?.Query ?? string.Empty;
            var token = _token;
            var cookie = ctx.Request.Headers["Cookie"];

            if (!WebDashboardAuth.IsAuthorized(path, query, token, cookie))
            {
                ctx.Response.StatusCode = 403;
                await WriteAsync(ctx.Response, "text/plain; charset=utf-8",
                    "403 Forbidden: требуется ключ доступа (key=...)\n").ConfigureAwait(false);
                return;
            }

            if (token.Length > 0 && WebDashboardAuth.HasValidQueryKey(query, token))
            {
                try { ctx.Response.Headers["Set-Cookie"] = WebDashboardAuth.BuildCookieHeader(token); } catch { }
            }

            if (path == "/api/sensors")
            {
                var json = JsonSerializer.Serialize(BuildPayload(), new JsonSerializerOptions
                {
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                await WriteAsync(ctx.Response, "application/json; charset=utf-8", json).ConfigureAwait(false);
                return;
            }

            if (path == "/" || path == "/index.html")
            {
                await WriteAsync(ctx.Response, "text/html; charset=utf-8", Page).ConfigureAwait(false);
                return;
            }

            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { }
        }
    }

    private object BuildPayload()
    {
        var items = _sensors.GetAll()
            .Select(s => new
            {
                hw = s.Hardware,
                name = s.Name,
                kind = s.Kind.ToString(),
                value = Math.Round(s.Value, 2),
                unit = s.Unit,
                min = Math.Round(s.Min, 2),
                max = Math.Round(s.Max, 2)
            })
            .ToList();
        var ips = GetLocalIPv4s();

        return new
        {
            time = DateTimeOffset.Now.ToString("HH:mm:ss"),
            ip = ips.Count > 0 ? ips[0] : string.Empty,
            ips,
            count = items.Count,
            sensors = items
        };
    }

    /// <summary>Primary LAN IPv4 address of this PC (empty when none found).</summary>
    public static string GetLocalIPv4() => GetLocalIPv4s().FirstOrDefault() ?? string.Empty;

    /// <summary>
    /// Local IPv4 addresses suitable for LAN access: Up, non-loopback, non-APIPA (169.254.x.x),
    /// private LAN ranges and physical adapters preferred over virtual ones.
    /// </summary>
    public static IReadOnlyList<string> GetLocalIPv4s()
    {
        var found = new List<(string Ip, int Score)>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                var name = ni.Name + " " + ni.Description;
                var virtualAdapter =
                    name.Contains("vEthernet", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Loopback", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase);

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = ua.Address;
                    if (IPAddress.IsLoopback(ip)) continue;
                    var b = ip.GetAddressBytes();
                    if (b.Length != 4) continue;
                    if (b[0] == 169 && b[1] == 254) continue; // APIPA / link-local

                    var score = 0;
                    if (b[0] == 192 && b[1] == 168) score = 0;
                    else if (b[0] == 10) score = 1;
                    else if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) score = 2;
                    else score = 3;
                    if (virtualAdapter) score += 10;
                    found.Add((ip.ToString(), score));
                }
            }
        }
        catch { /* ignore: return whatever was collected */ }

        return found
            .OrderBy(x => x.Score)
            .Select(x => x.Ip)
            .Distinct()
            .ToList();
    }

    private static async Task WriteAsync(HttpListenerResponse response, string contentType, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        response.ContentType = contentType;
        response.ContentLength64 = bytes.Length;
        response.Headers["Cache-Control"] = "no-store";
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        response.OutputStream.Close();
    }

    private const string Page = """
<!DOCTYPE html>
<html lang="ru">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>AIO-ST — мониторинг</title>
<style>
  :root { color-scheme: dark; }
  body { margin: 0; background: #14171c; color: #e6e8ec; font-family: 'Segoe UI', Arial, sans-serif; }
  .wrap { max-width: 900px; margin: 0 auto; padding: 12px; }
  h1 { font-size: 18px; margin: 0; }
  h1 b { color: #4f8cff; }
  .bar { display: flex; align-items: center; gap: 10px; margin-bottom: 10px; flex-wrap: wrap; }
  .time { color: #8b95a7; font-size: 13px; }
  input { flex: 1; min-width: 140px; background: #1d222b; border: 1px solid #2a313d; color: #e6e8ec;
          border-radius: 8px; padding: 7px 10px; font-size: 14px; }
  table { width: 100%; border-collapse: collapse; font-size: 13px; }
  th { text-align: left; color: #8b95a7; font-weight: 500; padding: 6px 8px; border-bottom: 1px solid #2a313d; position: sticky; top: 0; background: #14171c; }
  td { padding: 5px 8px; border-bottom: 1px solid #1c212a; }
  td.v { text-align: right; font-variant-numeric: tabular-nums; }
  td.u { color: #8b95a7; }
  tr:hover td { background: #181d25; }
  .hw { color: #8b95a7; }
</style>
</head>
<body>
<div class="wrap">
  <div class="bar">
    <h1>AIO<b>·</b>ST <span style="font-weight:400;color:#8b95a7">— мониторинг</span></h1>
    <span class="time" id="time">—</span>
    <input id="q" placeholder="Поиск датчика…">
  </div>
  <table>
    <thead><tr><th>Оборудование</th><th>Датчик</th><th style="text-align:right">Значение</th><th>Ед.</th></tr></thead>
    <tbody id="rows"></tbody>
  </table>
</div>
<script>
var last = [];
var q = document.getElementById('q');
function render() {
  var f = q.value.trim().toLowerCase();
  var html = '';
  for (var i = 0; i < last.length; i++) {
    var s = last[i];
    var t = (s.hw + ' ' + s.name).toLowerCase();
    if (f && t.indexOf(f) < 0) continue;
    html += '<tr><td class="hw">' + esc(s.hw) + '</td><td>' + esc(s.name) + '</td>' +
            '<td class="v">' + s.value + '</td><td class="u">' + esc(s.unit) + '</td></tr>';
  }
  document.getElementById('rows').innerHTML = html;
}
function esc(x) { return String(x).replace(/[&<>\"]/g, function (c) { return ({'&':'&amp;','<':'&lt;','>':'&gt;','\"':'&quot;'})[c]; }); }
function poll() {
  fetch('/api/sensors').then(function (r) { return r.json(); }).then(function (d) {
    last = d.sensors || [];
    document.getElementById('time').textContent = d.time + ' · ' + d.count + ' датчиков';
    render();
  }).catch(function () { document.getElementById('time').textContent = 'нет связи…'; });
}
q.addEventListener('input', render);
poll();
setInterval(poll, 2000);
</script>
</body>
</html>
""";
}
