using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

/// <summary>
/// Access control for the LAN web dashboard.
/// Empty token = open access (old behaviour). Non-empty token = "/", "/index.html",
/// "/api/sensors" and "/api/history" require ?key=TOKEN or the aiost_key cookie, otherwise 403.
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
            || string.Equals(p, "/api/sensors", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, "/api/history", StringComparison.OrdinalIgnoreCase);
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
///   GET /            — dark HTML page: sensor list with checkboxes / "+" and live canvas graphs
///                      (auto-refresh every 2 s, selection stored in localStorage + URL hash)
///   GET /api/sensors — JSON { time, ip, ips, count, sensors: [{ id, hw, name, kind, value, unit, min, max }] }
///   GET /api/history?ids=...&amp;points=600 — JSON array [{ id, hw, name, unit, kind, series: [[t, v], ...] }],
///                      id = hw + '|' + name (URL-encoded in ids, comma-separated), t = Unix time in ms UTC,
///                      points = max samples per sensor (default/max 600). When several sensors share the
///                      same hw+name (e.g. GPU Core as Load % and Temperature °C) their ids get a
///                      deterministic "|kind" suffix — /api/sensors reports the same id.
/// Server keeps a ring buffer of the last 600 samples per sensor (1 s tick + on /api/sensors requests);
/// sensors that disappeared from the sensor list are dropped.
/// Optional token protection via WebDashboardAuth (key query param or cookie).
/// Listens on http://+:{port}/ (needs admin/urlacl — the app runs elevated);
/// falls back to http://localhost:{port}/ when the wildcard prefix is not permitted.
/// </summary>
public sealed class WebDashboardService : IDisposable
{
    /// <summary>Samples kept per sensor (ring buffer).</summary>
    public const int MaxHistoryPoints = 600;

    /// <summary>Minimum interval between automatic samples triggered by HTTP requests.</summary>
    private const int SampleThrottleMs = 900;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly ISensorService _sensors;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private volatile string _token = string.Empty;

    private readonly record struct Sample(long T, double V);

    private sealed class SeriesState
    {
        public string Hw = "";
        public string Name = "";
        public string Unit = "";
        public string Kind = "";
        public readonly List<Sample> Samples = new();
    }

    private readonly object _histLock = new();
    private readonly Dictionary<string, SeriesState> _history = new(StringComparer.Ordinal);
    private long _lastSampleTick;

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
            _ = Task.Run(() => SampleLoopAsync(cts.Token));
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

    // ---------- History ring buffer ----------

    /// <summary>Sensor identifier used by the history API: hw + '|' + name.</summary>
    public static string BuildSensorId(string? hw, string? name) =>
        (hw ?? string.Empty) + "|" + (name ?? string.Empty);

    /// <summary>
    /// Pairs every sensor with its API id. The id is hw + '|' + name; when several sensors of the
    /// current list share the same hw+name (e.g. GPU Core Load % and GPU Core Temperature °C),
    /// all of them get a deterministic "|kind" suffix so their series never mix.
    /// </summary>
    private static List<(SensorItem Item, string Id)> WithIds(IReadOnlyList<SensorItem>? all)
    {
        var list = new List<(SensorItem Item, string Id)>();
        if (all is null) return list;

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in all)
        {
            if (s is null) continue;
            var baseId = BuildSensorId(s.Hardware, s.Name);
            counts[baseId] = counts.TryGetValue(baseId, out var c) ? c + 1 : 1;
            list.Add((s, baseId));
        }
        for (var i = 0; i < list.Count; i++)
        {
            var (s, baseId) = list[i];
            if (counts[baseId] > 1)
                list[i] = (s, baseId + "|" + s.Kind);
        }
        return list;
    }

    /// <summary>Number of sensors currently tracked in the history buffer.</summary>
    public int HistorySensorCount
    {
        get { lock (_histLock) return _history.Count; }
    }

    /// <summary>
    /// Records one sample of every current sensor (value + timestamp) into the ring buffer,
    /// updates metadata (hw/name/unit/kind) and drops sensors that are no longer reported.
    /// </summary>
    public void RecordSample()
    {
        IReadOnlyList<SensorItem>? all;
        try { all = _sensors.GetAll(); }
        catch { return; }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_histLock)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (s, id) in WithIds(all))
            {
                seen.Add(id);
                if (!_history.TryGetValue(id, out var st))
                {
                    st = new SeriesState();
                    _history[id] = st;
                }
                st.Hw = s.Hardware ?? string.Empty;
                st.Name = s.Name ?? string.Empty;
                st.Unit = s.Unit ?? string.Empty;
                st.Kind = s.Kind.ToString();

                var t = now;
                if (st.Samples.Count > 0 && t <= st.Samples[^1].T)
                    t = st.Samples[^1].T + 1; // keep timestamps strictly increasing
                st.Samples.Add(new Sample(t, Math.Round(s.Value, 2)));
                if (st.Samples.Count > MaxHistoryPoints)
                    st.Samples.RemoveRange(0, st.Samples.Count - MaxHistoryPoints);
            }

            // drop sensors that are no longer present
            if (_history.Count > seen.Count)
            {
                foreach (var id in _history.Keys.Where(k => !seen.Contains(k)).ToList())
                    _history.Remove(id);
            }

            Volatile.Write(ref _lastSampleTick, Environment.TickCount64);
        }
    }

    /// <summary>Samples at most once per <see cref="SampleThrottleMs"/> (used by HTTP handlers).</summary>
    private void MaybeRecordSample()
    {
        var last = Volatile.Read(ref _lastSampleTick);
        if (last != 0 && Environment.TickCount64 - last < SampleThrottleMs) return;
        RecordSample();
    }

    private async Task SampleLoopAsync(CancellationToken token)
    {
        try
        {
            RecordSample();
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (!token.IsCancellationRequested)
            {
                if (!await timer.WaitForNextTickAsync(token).ConfigureAwait(false)) break;
                RecordSample();
            }
        }
        catch (OperationCanceledException) { }
        catch { /* never crash the dashboard because of sampling */ }
    }

    // ---------- HTTP ----------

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
                MaybeRecordSample();
                var json = JsonSerializer.Serialize(BuildPayload(), JsonOpts);
                await WriteAsync(ctx.Response, "application/json; charset=utf-8", json).ConfigureAwait(false);
                return;
            }

            if (path == "/api/history")
            {
                MaybeRecordSample();
                var ids = GetQueryParam(query, "ids");
                var points = ParsePoints(GetQueryParam(query, "points"));
                var json = JsonSerializer.Serialize(BuildHistoryPayload(ids, points), JsonOpts);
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

    private static string? GetQueryParam(string? query, string name)
    {
        if (string.IsNullOrEmpty(query)) return null;
        var q = query!.StartsWith('?') ? query[1..] : query;
        foreach (var part in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var key = eq < 0 ? part : part[..eq];
            if (!string.Equals(WebUtility.UrlDecode(key), name, StringComparison.OrdinalIgnoreCase)) continue;
            return eq < 0 ? string.Empty : part[(eq + 1)..];
        }
        return null;
    }

    private static int ParsePoints(string? raw)
    {
        if (int.TryParse(raw, out var n)) return Math.Clamp(n, 1, MaxHistoryPoints);
        return MaxHistoryPoints;
    }

    private object BuildPayload()
    {
        var items = WithIds(_sensors.GetAll())
            .Select(p =>
            {
                var s = p.Item;
                return new
                {
                    id = p.Id,
                    hw = s.Hardware,
                    name = s.Name,
                    kind = s.Kind.ToString(),
                    value = Math.Round(s.Value, 2),
                    unit = s.Unit,
                    min = Math.Round(s.Min, 2),
                    max = Math.Round(s.Max, 2)
                };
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

    /// <summary>
    /// History payload: JSON array of { id, hw, name, unit, kind, series: [[t, v], ...] }.
    /// ids (raw, comma-separated, URL-encoded ids) selects/filters sensors; empty = all tracked sensors.
    /// </summary>
    private object BuildHistoryPayload(string? idsParam, int points)
    {
        List<string>? want = null;
        if (!string.IsNullOrWhiteSpace(idsParam))
        {
            want = new List<string>();
            foreach (var raw in idsParam!.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string id;
                try { id = WebUtility.UrlDecode(raw) ?? string.Empty; }
                catch { id = raw; }
                id = id.Trim();
                if (id.Length > 0) want.Add(id);
            }
        }

        var result = new List<object>();
        lock (_histLock)
        {
            List<KeyValuePair<string, SeriesState>> source;
            if (want is { Count: > 0 })
            {
                source = new List<KeyValuePair<string, SeriesState>>();
                var added = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in want)
                {
                    if (!added.Add(id)) continue;
                    if (_history.TryGetValue(id, out var st))
                        source.Add(new KeyValuePair<string, SeriesState>(id, st));
                }
            }
            else
            {
                source = _history
                    .OrderBy(kv => kv.Value.Hw, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(kv => kv.Value.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(kv => new KeyValuePair<string, SeriesState>(kv.Key, kv.Value))
                    .ToList();
            }

            foreach (var kv in source)
            {
                var st = kv.Value;
                var picked = Downsample(st.Samples, points);
                result.Add(new
                {
                    id = kv.Key,
                    hw = st.Hw,
                    name = st.Name,
                    unit = st.Unit,
                    kind = st.Kind,
                    series = picked.Select(p => new object[] { p.T, p.V }).ToList()
                });
            }
        }
        return result;
    }

    /// <summary>Returns at most <paramref name="points"/> samples, evenly spread over the buffer (keeps the last one).</summary>
    private static List<Sample> Downsample(List<Sample> src, int points)
    {
        if (src.Count <= points) return new List<Sample>(src);
        if (points <= 1) return new List<Sample> { src[^1] };
        var res = new List<Sample>(points);
        for (var i = 0; i < points; i++)
        {
            var idx = (int)Math.Round(i * (src.Count - 1) / (double)(points - 1));
            res.Add(src[idx]);
        }
        return res;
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
  * { box-sizing: border-box; }
  body { margin: 0; background: #14171c; color: #e6e8ec; font-family: 'Segoe UI', Arial, sans-serif; }
  .wrap { max-width: 1200px; margin: 0 auto; padding: 12px; }
  h1 { font-size: 18px; margin: 0; }
  h1 b { color: #4f8cff; }
  .bar { display: flex; align-items: center; gap: 10px; margin-bottom: 10px; flex-wrap: wrap; }
  .time { color: #8b95a7; font-size: 13px; }
  input { flex: 1; min-width: 140px; background: #1d222b; border: 1px solid #2a313d; color: #e6e8ec;
          border-radius: 8px; padding: 7px 10px; font-size: 14px; }
  button { background: #1d222b; color: #e6e8ec; border: 1px solid #2a313d; border-radius: 8px;
           padding: 7px 12px; font-size: 14px; cursor: pointer; }
  button:hover { border-color: #4f8cff; }
  button.primary { background: #2a4a80; border-color: #4f8cff; }
  button:disabled { opacity: .45; cursor: default; }
  table { width: 100%; border-collapse: collapse; font-size: 13px; }
  th { text-align: left; color: #8b95a7; font-weight: 500; padding: 6px 8px; border-bottom: 1px solid #2a313d; position: sticky; top: 0; background: #14171c; }
  td { padding: 5px 8px; border-bottom: 1px solid #1c212a; }
  td.v { text-align: right; font-variant-numeric: tabular-nums; }
  td.u { color: #8b95a7; }
  td.act { width: 1%; white-space: nowrap; }
  tr:hover td { background: #181d25; }
  .hw { color: #8b95a7; }
  .addbtn { padding: 2px 9px; font-size: 15px; line-height: 1.2; border-radius: 6px; }
  input[type=checkbox] { width: 18px; height: 18px; accent-color: #4f8cff; cursor: pointer; flex: none; vertical-align: middle; }
  #charts { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 520px), 1fr)); gap: 10px; }
  .card { background: #181d25; border: 1px solid #2a313d; border-radius: 10px; padding: 10px; min-width: 0; overflow: hidden; }
  .card.single { grid-column: 1 / -1; }
  .card .head { display: flex; justify-content: space-between; align-items: baseline; gap: 8px; flex-wrap: wrap; }
  .card .name { font-size: 14px; font-weight: 600; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .card .val { font-size: 16px; font-weight: 600; color: #4f8cff; font-variant-numeric: tabular-nums; white-space: nowrap; }
  .card .sub { color: #8b95a7; font-size: 12px; margin: 2px 0 6px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  canvas { display: block; width: 100%; height: 200px; }
  .card.single canvas { height: 300px; }
  .empty { color: #8b95a7; text-align: center; padding: 40px 10px; }
  .hidden { display: none !important; }
</style>
</head>
<body>
<div class="wrap">
  <div class="bar">
    <h1>AIO<b>·</b>ST <span style="font-weight:400;color:#8b95a7">— мониторинг</span></h1>
    <span class="time" id="time">—</span>
  </div>

  <div id="listView">
    <div class="bar">
      <input id="q" placeholder="Поиск датчика…">
      <button id="openCharts" class="primary" disabled>Графики (<span id="selCount">0</span>)</button>
    </div>
    <table>
      <thead><tr><th></th><th>Оборудование</th><th>Датчик</th><th style="text-align:right">Значение</th><th>Ед.</th><th></th></tr></thead>
      <tbody id="rows"></tbody>
    </table>
    <div id="listEmpty" class="empty hidden">Нет датчиков</div>
  </div>

  <div id="chartsView" class="hidden">
    <div class="bar">
      <button id="backBtn">← Назад</button>
    </div>
    <div id="charts"></div>
  </div>
</div>
<script>
var last = [];
var selected = [];
var view = 'list';
var charts = [];
var STORE_KEY = 'aiost_dash_selected';
var q = document.getElementById('q');
var listView = document.getElementById('listView');
var chartsView = document.getElementById('chartsView');
var timeEl = document.getElementById('time');

function esc(x) {
  return String(x).replace(/[&<>"']/g, function (c) {
    return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
  });
}
function fmt(v) { return String(Math.round(v * 100) / 100); }
function hhmmss(t) {
  var d = new Date(t);
  function p(n) { return n < 10 ? '0' + n : '' + n; }
  return p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds());
}
function dedupe(a) {
  var out = [];
  for (var i = 0; i < a.length; i++) if (out.indexOf(a[i]) < 0) out.push(a[i]);
  return out;
}
function parseHashIds() {
  var h = (location.hash || '').replace(/^#/, '');
  if (!h) return null;
  var parts = h.split('&');
  for (var i = 0; i < parts.length; i++) {
    var eq = parts[i].indexOf('=');
    if (eq <= 0) continue;
    if (parts[i].slice(0, eq) !== 'ids') continue;
    try {
      var v = decodeURIComponent(parts[i].slice(eq + 1));
      return v.split(',').filter(function (x) { return x.length > 0; });
    } catch (e) { return null; }
  }
  return null;
}
function saveSelected() {
  try { localStorage.setItem(STORE_KEY, JSON.stringify(selected)); } catch (e) {}
  var hash = selected.length ? '#ids=' + encodeURIComponent(selected.join(',')) : '';
  try { history.replaceState(null, '', location.pathname + location.search + hash); }
  catch (e) { location.hash = hash; }
}
function updateSelCount() {
  document.getElementById('selCount').textContent = String(selected.length);
  document.getElementById('openCharts').disabled = selected.length === 0;
}

// ---------- sensor list ----------
function render() {
  if (view !== 'list') return;
  var f = (q.value || '').trim().toLowerCase();
  var html = '';
  for (var i = 0; i < last.length; i++) {
    var s = last[i];
    var id = s.id || (s.hw + '|' + s.name);
    var sel = selected.indexOf(id) >= 0;
    var t = (s.hw + ' ' + s.name).toLowerCase();
    if (f && t.indexOf(f) < 0) continue;
    html += '<tr>' +
      '<td class="act"><input type="checkbox" data-id="' + esc(id) + '"' + (sel ? ' checked' : '') + '></td>' +
      '<td class="hw">' + esc(s.hw) + '</td><td>' + esc(s.name) + '</td>' +
      '<td class="v">' + s.value + '</td><td class="u">' + esc(s.unit) + '</td>' +
      '<td class="act"><button class="addbtn" data-add="' + esc(id) + '" title="Показать график">+</button></td></tr>';
  }
  document.getElementById('rows').innerHTML = html;
  document.getElementById('listEmpty').classList.toggle('hidden', html.length > 0);
  updateSelCount();
}
function pollSensors() {
  fetch('/api/sensors').then(function (r) {
    if (!r.ok) throw new Error('http ' + r.status);
    return r.json();
  }).then(function (d) {
    last = d.sensors || [];
    if (view === 'list') {
      timeEl.textContent = d.time + ' · ' + d.count + ' датчиков' + (selected.length ? ' · выбрано: ' + selected.length : '');
      render();
    }
  }).catch(function () { timeEl.textContent = 'нет связи…'; });
}

// ---------- charts ----------
function rebuildCharts() {
  var box = document.getElementById('charts');
  box.innerHTML = '';
  charts = [];
  if (!selected.length) {
    box.innerHTML = '<div class="empty">Датчики не выбраны. Нажмите «← Назад» и отметьте датчики.</div>';
    return;
  }
  var single = selected.length === 1;
  for (var i = 0; i < selected.length; i++) {
    var id = selected[i];
    var card = document.createElement('div');
    card.className = 'card' + (single ? ' single' : '');
    var head = document.createElement('div');
    head.className = 'head';
    var nameEl = document.createElement('div');
    nameEl.className = 'name';
    var valEl = document.createElement('div');
    valEl.className = 'val';
    head.appendChild(nameEl);
    head.appendChild(valEl);
    var sub = document.createElement('div');
    sub.className = 'sub';
    var cv = document.createElement('canvas');
    card.appendChild(head);
    card.appendChild(sub);
    card.appendChild(cv);
    box.appendChild(card);
    var parts = id.split('|');
    nameEl.textContent = parts.length > 1 ? parts.slice(1).join('|') : id;
    sub.textContent = parts[0] || '';
    charts.push({ id: id, canvas: cv, ctx: cv.getContext('2d'), nameEl: nameEl, valEl: valEl, sub: sub, data: null });
  }
  drawAll();
}
function pollHistory() {
  if (view !== 'charts' || !selected.length) return;
  var url = '/api/history?points=600&ids=' + selected.map(encodeURIComponent).join(',');
  fetch(url).then(function (r) {
    if (!r.ok) throw new Error('http ' + r.status);
    return r.json();
  }).then(function (arr) {
    var map = {};
    for (var i = 0; i < arr.length; i++) map[arr[i].id] = arr[i];
    for (var j = 0; j < charts.length; j++) charts[j].data = map[charts[j].id] || null;
    timeEl.textContent = hhmmss(Date.now()) + ' · ' + charts.length + ' графиков';
    drawAll();
  }).catch(function () { timeEl.textContent = 'нет связи…'; });
}
function drawAll() {
  for (var i = 0; i < charts.length; i++) drawChart(charts[i]);
}
function drawChart(c) {
  var cv = c.canvas;
  var ctx = c.ctx;
  var w = cv.clientWidth;
  var h = cv.clientHeight;
  if (!w || !h) return;
  var dpr = window.devicePixelRatio || 1;
  var cw = Math.round(w * dpr), ch = Math.round(h * dpr);
  if (cv.width !== cw || cv.height !== ch) { cv.width = cw; cv.height = ch; }
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, w, h);
  var d = c.data;
  if (d) {
    c.nameEl.textContent = d.name || c.id;
    c.sub.textContent = d.hw || '';
  }
  var pts = d && d.series ? d.series : [];
  if (!pts.length) {
    ctx.fillStyle = '#8b95a7';
    ctx.font = '13px Segoe UI, Arial, sans-serif';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText('нет данных', w / 2, h / 2);
    c.valEl.textContent = '—';
    return;
  }
  var lastPt = pts[pts.length - 1];
  var unit = d.unit || '';
  c.valEl.textContent = fmt(lastPt[1]) + (unit === '%' ? '%' : (unit ? ' ' + unit : ''));
  var vmin = Infinity, vmax = -Infinity;
  for (var i = 0; i < pts.length; i++) {
    var v = pts[i][1];
    if (v < vmin) vmin = v;
    if (v > vmax) vmax = v;
  }
  var isPct = unit === '%' || d.kind === 'Load';
  var lo, hi;
  if (isPct) {
    lo = 0;
    hi = Math.max(100, vmax * 1.05);
  } else {
    var span = vmax - vmin;
    if (span < 1e-9) {
      var pad = Math.max(Math.abs(vmax) * 0.05, 1);
      lo = vmin - pad;
      hi = vmax + pad;
    } else {
      lo = vmin - span * 0.1;
      hi = vmax + span * 0.1;
    }
  }
  if (hi - lo < 1e-9) hi = lo + 1;
  var padL = 46, padR = 10, padT = 8, padB = 22;
  var plotW = w - padL - padR, plotH = h - padT - padB;
  var t0 = pts[0][0], t1 = lastPt[0];
  if (t1 <= t0) t1 = t0 + 1;
  function X(t) { return padL + (t - t0) / (t1 - t0) * plotW; }
  function Y(v) { return padT + (1 - (v - lo) / (hi - lo)) * plotH; }
  ctx.font = '11px Segoe UI, Arial, sans-serif';
  ctx.lineWidth = 1;
  var rows = 4;
  for (var g = 0; g <= rows; g++) {
    var gv = lo + (hi - lo) * g / rows;
    var gy = Math.round(Y(gv)) + 0.5;
    ctx.strokeStyle = '#2a313d';
    ctx.beginPath();
    ctx.moveTo(padL, gy);
    ctx.lineTo(w - padR, gy);
    ctx.stroke();
    ctx.fillStyle = '#8b95a7';
    ctx.textAlign = 'right';
    ctx.textBaseline = 'middle';
    ctx.fillText(String(Math.round(gv * 10) / 10), padL - 6, gy);
  }
  ctx.fillStyle = '#8b95a7';
  ctx.textBaseline = 'top';
  ctx.textAlign = 'left';
  ctx.fillText(hhmmss(t0), padL, h - padB + 6);
  ctx.textAlign = 'right';
  ctx.fillText(hhmmss(t1), w - padR, h - padB + 6);
  if (pts.length > 1) {
    ctx.textAlign = 'center';
    ctx.fillText(hhmmss((t0 + t1) / 2), padL + plotW / 2, h - padB + 6);
  }
  ctx.strokeStyle = '#4f8cff';
  ctx.lineWidth = 2;
  ctx.lineJoin = 'round';
  ctx.lineCap = 'round';
  ctx.beginPath();
  for (var j = 0; j < pts.length; j++) {
    var px = X(pts[j][0]);
    var py = Y(pts[j][1]);
    if (j === 0) ctx.moveTo(px, py); else ctx.lineTo(px, py);
  }
  ctx.stroke();
  ctx.fillStyle = '#4f8cff';
  ctx.beginPath();
  ctx.arc(X(lastPt[0]), Y(lastPt[1]), 2.5, 0, Math.PI * 2);
  ctx.fill();
}

function setView(v) {
  view = v;
  listView.className = v === 'list' ? '' : 'hidden';
  chartsView.className = v === 'charts' ? '' : 'hidden';
  if (v === 'charts') {
    rebuildCharts();
    pollHistory();
  } else {
    pollSensors();
  }
}

// ---------- selection events ----------
document.getElementById('rows').addEventListener('change', function (e) {
  var t = e.target;
  if (!t || t.type !== 'checkbox') return;
  var id = t.getAttribute('data-id');
  if (!id) return;
  if (t.checked) {
    if (selected.indexOf(id) < 0) selected.push(id);
  } else {
    selected = selected.filter(function (x) { return x !== id; });
  }
  saveSelected();
  updateSelCount();
  if (view === 'list') pollSensors();
});
document.getElementById('rows').addEventListener('click', function (e) {
  var b = e.target && e.target.closest ? e.target.closest('[data-add]') : null;
  if (!b) return;
  var id = b.getAttribute('data-add');
  if (!id) return;
  if (selected.indexOf(id) < 0) selected.push(id);
  saveSelected();
  updateSelCount();
  setView('charts');
});
document.getElementById('openCharts').addEventListener('click', function () {
  if (selected.length) setView('charts');
});
document.getElementById('backBtn').addEventListener('click', function () { setView('list'); });
q.addEventListener('input', render);
window.addEventListener('resize', function () { if (view === 'charts') drawAll(); });
window.addEventListener('hashchange', function () {
  var h = parseHashIds();
  if (!h) return;
  selected = dedupe(h);
  saveSelected();
  updateSelCount();
  if (view === 'charts') { rebuildCharts(); pollHistory(); } else { setView('charts'); }
});

// ---------- init ----------
var hashIds = parseHashIds();
if (hashIds) {
  selected = dedupe(hashIds);
  saveSelected();
  updateSelCount();
  setView('charts');
} else {
  try {
    var stored = localStorage.getItem(STORE_KEY);
    if (stored) selected = dedupe(JSON.parse(stored) || []);
  } catch (e) { selected = []; }
  updateSelCount();
  setView('list');
}

setInterval(function () {
  if (view === 'list') pollSensors(); else pollHistory();
}, 2000);
</script>
</body>
</html>
""";
}
