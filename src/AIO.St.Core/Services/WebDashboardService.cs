using System.IO.Compression;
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

    /// <summary>PWA manifest path.</summary>
    public const string ManifestPath = "/manifest.webmanifest";

    /// <summary>Service worker script path.</summary>
    public const string ServiceWorkerPath = "/sw.js";

    /// <summary>PWA icon paths (192x192 and 512x512 PNG).</summary>
    public const string Icon192Path = "/icon-192.png";
    public const string Icon512Path = "/icon-512.png";

    /// <summary>Theme/background colour used by the manifest, meta tag and icon.</summary>
    public const string ThemeColor = "#101418";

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
                if (path == "/" || path == "/index.html")
                {
                    // PWA start_url "/" has no ?key= — show a key entry page instead of plain text
                    await WriteAsync(ctx.Response, "text/html; charset=utf-8", LoginPage).ConfigureAwait(false);
                }
                else
                {
                    await WriteAsync(ctx.Response, "text/plain; charset=utf-8",
                        "403 Forbidden: требуется ключ доступа (key=...)\n").ConfigureAwait(false);
                }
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

            if (path == "/")
            {
                await WriteAsync(ctx.Response, "text/html; charset=utf-8", Page).ConfigureAwait(false);
                return;
            }

            if (path == "/index.html")
            {
                await WriteAsync(ctx.Response, "text/html; charset=utf-8", Page).ConfigureAwait(false);
                return;
            }

            if (path == ManifestPath)
            {
                await WriteAsync(ctx.Response, "application/manifest+json; charset=utf-8", ManifestJson).ConfigureAwait(false);
                return;
            }

            if (path == ServiceWorkerPath)
            {
                await WriteAsync(ctx.Response, "application/javascript; charset=utf-8", ServiceWorkerJs).ConfigureAwait(false);
                return;
            }

            if (path == Icon192Path || path == "/favicon.ico")
            {
                await WriteBytesAsync(ctx.Response, "image/png", GetIconPng(192), cacheable: true).ConfigureAwait(false);
                return;
            }

            if (path == Icon512Path)
            {
                await WriteBytesAsync(ctx.Response, "image/png", GetIconPng(512), cacheable: true).ConfigureAwait(false);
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

    /// <summary>
    /// One adapter as seen when selecting the LAN address (plain data so the selection is testable).
    /// </summary>
    public sealed record LanAdapterCandidate(
        string Name,
        string Description,
        NetworkInterfaceType Type,
        OperationalStatus Status,
        IReadOnlyList<string> Ipv4Addresses);

    /// <summary>
    /// Adapter name/description markers of virtual, tunnel, debug or otherwise non-LAN adapters
    /// that must never be offered to a phone on the local Wi-Fi (case-insensitive substring match).
    /// </summary>
    public static readonly string[] VirtualAdapterMarkers =
    {
        "kerio",             // Kerio Virtual Network Adapter
        "parsec",            // Parsec Virtual Display Adapter
        "wan miniport",      // WAN Miniport (IKEv2/IP/PPPOE/PPTP/SSTP)
        "kernel debug",      // Microsoft Kernel Debug Network Adapter
        "hyper-v",           // Hyper-V Virtual Ethernet Adapter
        "vethernet",         // Hyper-V Default Switch
        "wsl",               // WSL virtual switch
        "loopback",          // Microsoft Loopback / KM-TEST
        "bluetooth",         // Bluetooth PAN
        "vmware",            // VMware VMnet adapters
        "virtualbox",        // VirtualBox Host-Only
        "vbox",
        "teredo",            // Teredo Tunneling Pseudo-Interface
        "isatap",            // ISATAP tunnel
        "virtual",           // any "Virtual ..." adapter
        "vpn",               // VPN client adapters
        "wireguard",         // WireGuard tunnel
        "openvpn",
        "tap-windows",       // TAP-Windows adapters
        "wintun",
        "tailscale",
        "zerotier",
        "hamachi",
        "tunnel"
    };

    /// <summary>True when an adapter name/description belongs to a virtual/non-LAN adapter.</summary>
    public static bool IsVirtualAdapterName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        foreach (var marker in VirtualAdapterMarkers)
        {
            if (name!.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }

    /// <summary>True for adapter types that can carry a LAN (Ethernet / Wi-Fi and close variants).</summary>
    public static bool IsPhysicalLanAdapterType(NetworkInterfaceType type) =>
        type == NetworkInterfaceType.Ethernet ||
        type == NetworkInterfaceType.GigabitEthernet ||
        type == NetworkInterfaceType.FastEthernetT ||
        type == NetworkInterfaceType.FastEthernetFx ||
        type == NetworkInterfaceType.Ethernet3Megabit ||
        type == NetworkInterfaceType.Wireless80211;

    /// <summary>True when the IPv4 literal is in a private LAN range (192.168/16, 10/8, 172.16-31/12).</summary>
    public static bool IsPrivateLanIPv4(IPAddress? address)
    {
        if (address is null || address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        if (b.Length != 4) return false;
        if (b[0] == 192 && b[1] == 168) return true;
        if (b[0] == 10) return true;
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
        return false;
    }

    /// <summary>
    /// Selects LAN IPv4 addresses from adapter snapshots, best first.
    /// Virtual/tunnel/debug/loopback/Bluetooth adapters are excluded; physical Ethernet/Wi-Fi
    /// adapters with private addresses win (192.168.* then 10.* then 172.16-31.*); non-private
    /// addresses of physical adapters are kept only as a last-resort fallback.
    /// </summary>
    public static IReadOnlyList<string> SelectLanIPv4s(IEnumerable<LanAdapterCandidate>? adapters)
    {
        if (adapters is null) return Array.Empty<string>();
        var found = new List<(string Ip, int Score)>();
        try
        {
            foreach (var ni in adapters)
            {
                if (ni is null) continue;
                if (ni.Status != OperationalStatus.Up) continue;
                if (ni.Type == NetworkInterfaceType.Loopback || ni.Type == NetworkInterfaceType.Tunnel ||
                    ni.Type == NetworkInterfaceType.Ppp)
                    continue;

                var names = (ni.Name ?? string.Empty) + " " + (ni.Description ?? string.Empty);
                if (IsVirtualAdapterName(names)) continue;

                var physical = IsPhysicalLanAdapterType(ni.Type);
                if (ni.Ipv4Addresses is null) continue;

                foreach (var raw in ni.Ipv4Addresses)
                {
                    if (!IPAddress.TryParse(raw?.Trim(), out var ip)) continue;
                    if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(ip)) continue;
                    var b = ip.GetAddressBytes();
                    if (b.Length != 4) continue;
                    if (b[0] == 169 && b[1] == 254) continue; // APIPA / link-local
                    if (b[0] == 0 || b[0] >= 224) continue;    // unspecified / multicast / broadcast

                    int score;
                    if (b[0] == 192 && b[1] == 168) score = 0;
                    else if (b[0] == 10) score = 2;
                    else if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) score = 4;
                    else score = 80; // public / other: fallback only
                    if (!physical) score += 10;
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

    /// <summary>Primary LAN IPv4 address of this PC (empty when none found).</summary>
    public static string GetLocalIPv4() => GetLocalIPv4s().FirstOrDefault() ?? string.Empty;

    /// <summary>
    /// Local IPv4 addresses suitable for LAN access: Up, non-loopback, non-APIPA (169.254.x.x),
    /// virtual/tunnel adapters excluded, physical Ethernet/Wi-Fi with private LAN addresses first.
    /// </summary>
    public static IReadOnlyList<string> GetLocalIPv4s()
    {
        var candidates = new List<LanAdapterCandidate>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    if (ni is null) continue;
                    var ips = new List<string>();
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        ips.Add(ua.Address.ToString());
                    }
                    candidates.Add(new LanAdapterCandidate(
                        ni.Name ?? string.Empty,
                        ni.Description ?? string.Empty,
                        ni.NetworkInterfaceType,
                        ni.OperationalStatus,
                        ips));
                }
                catch { /* adapter disappeared / not readable */ }
            }
        }
        catch { /* no network stack available — empty list */ }
        return SelectLanIPv4s(candidates);
    }

    private static Task WriteAsync(HttpListenerResponse response, string contentType, string body) =>
        WriteBytesAsync(response, contentType, Encoding.UTF8.GetBytes(body));

    private static async Task WriteBytesAsync(HttpListenerResponse response, string contentType, byte[] body, bool cacheable = false)
    {
        response.ContentType = contentType;
        response.ContentLength64 = body.Length;
        response.Headers["Cache-Control"] = cacheable ? "public, max-age=86400" : "no-store";
        await response.OutputStream.WriteAsync(body).ConfigureAwait(false);
        response.OutputStream.Close();
    }

    // ---------- PWA assets ----------

    private const string ManifestJson = """
{
  "name": "AIO-ST",
  "short_name": "AIO-ST",
  "description": "Мониторинг датчиков AIO-ST",
  "lang": "ru",
  "id": "/",
  "start_url": "/",
  "scope": "/",
  "display": "standalone",
  "orientation": "any",
  "background_color": "#101418",
  "theme_color": "#101418",
  "icons": [
    { "src": "/icon-192.png", "sizes": "192x192", "type": "image/png", "purpose": "any" },
    { "src": "/icon-512.png", "sizes": "512x512", "type": "image/png", "purpose": "any" }
  ]
}
""";

    private const string ServiceWorkerJs = """
/* AIO-ST service worker: offline shell cache, network-first API, offline stub */
const CACHE_NAME = 'aiost-pwa-v1';
const SHELL_KEY = '/';
const MANIFEST_URL = '/manifest.webmanifest';
const ICON_192 = '/icon-192.png';
const ICON_512 = '/icon-512.png';
const OFFLINE_HTML = '<!DOCTYPE html><html lang="ru"><head><meta charset="utf-8">' +
  '<meta name="viewport" content="width=device-width, initial-scale=1">' +
  '<meta name="theme-color" content="#101418">' +
  '<title>AIO-ST — нет сети</title>' +
  '<style>body{margin:0;background:#101418;color:#e6e8ec;font-family:"Segoe UI",Arial,sans-serif;' +
  'display:flex;min-height:100vh;align-items:center;justify-content:center;text-align:center}' +
  'div{padding:24px}h1{font-size:18px;margin:0 0 8px}p{color:#8b95a7;font-size:13px;margin:0 0 16px}' +
  'button{background:#2a4a80;color:#e6e8ec;border:1px solid #4f8cff;border-radius:8px;padding:8px 14px;font-size:14px;cursor:pointer}' +
  '</style></head><body><div><h1>AIO-ST — нет сети</h1>' +
  '<p>Сервер мониторинга недоступен. Проверьте Wi-Fi и попробуйте снова.</p>' +
  '<button onclick="location.reload()">Обновить</button></div></body></html>';
const OFFLINE_JSON = JSON.stringify({ offline: true, error: 'offline', sensors: [], count: 0 });

self.addEventListener('install', function (event) {
  event.waitUntil(
    caches.open(CACHE_NAME).then(function (cache) {
      return Promise.all([
        cache.add(new Request(SHELL_KEY, { cache: 'reload' })).catch(function () {}),
        cache.add(new Request(MANIFEST_URL, { cache: 'reload' })).catch(function () {}),
        cache.add(new Request(ICON_192, { cache: 'reload' })).catch(function () {}),
        cache.add(new Request(ICON_512, { cache: 'reload' })).catch(function () {})
      ]);
    }).then(function () { return self.skipWaiting(); })
  );
});

self.addEventListener('activate', function (event) {
  event.waitUntil(
    caches.keys().then(function (keys) {
      return Promise.all(keys.filter(function (k) { return k !== CACHE_NAME; })
        .map(function (k) { return caches.delete(k); }));
    }).then(function () { return self.clients.claim(); })
  );
});

function isNavigation(request) {
  return request.mode === 'navigate' ||
    (request.method === 'GET' && request.headers.get('accept') &&
     request.headers.get('accept').indexOf('text/html') >= 0);
}

self.addEventListener('fetch', function (event) {
  var request = event.request;
  if (request.method !== 'GET') return;
  var url = new URL(request.url);
  if (url.origin !== self.location.origin) return;

  // API: network-first, offline JSON stub on failure
  if (url.pathname.indexOf('/api/') === 0) {
    event.respondWith(
      fetch(request).catch(function () {
        return new Response(OFFLINE_JSON, {
          status: 503,
          headers: { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' }
        });
      })
    );
    return;
  }

  // Shell HTML: network-first (keeps 403 key prompt intact), cache successful page, offline fallback
  if (isNavigation(request) || url.pathname === SHELL_KEY || url.pathname === '/index.html') {
    event.respondWith(
      fetch(request).then(function (response) {
        if (response && response.ok) {
          var copy = response.clone();
          caches.open(CACHE_NAME).then(function (cache) { cache.put(SHELL_KEY, copy); })
            .catch(function () {});
        }
        return response;
      }).catch(function () {
        return caches.match(SHELL_KEY).then(function (cached) {
          return cached || new Response(OFFLINE_HTML, {
            status: 503,
            headers: { 'Content-Type': 'text/html; charset=utf-8' }
          });
        });
      })
    );
    return;
  }

  // Manifest / icons / other static assets: cache-first with network fill
  event.respondWith(
    caches.match(request).then(function (cached) {
      if (cached) return cached;
      return fetch(request).then(function (response) {
        if (response && response.ok) {
          var copy = response.clone();
          caches.open(CACHE_NAME).then(function (cache) { cache.put(request, copy); })
            .catch(function () {});
        }
        return response;
      }).catch(function () {
        return new Response('', { status: 504, statusText: 'Offline' });
      });
    })
  );
});
""";

    private const string LoginPage = """
<!DOCTYPE html>
<html lang="ru">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="theme-color" content="#101418">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-title" content="AIO-ST">
<link rel="manifest" href="/manifest.webmanifest">
<link rel="icon" type="image/png" sizes="192x192" href="/icon-192.png">
<title>AIO-ST — вход</title>
<style>
  :root { color-scheme: dark; }
  * { box-sizing: border-box; }
  body { margin: 0; background: #101418; color: #e6e8ec; font-family: 'Segoe UI', Arial, sans-serif;
         display: flex; min-height: 100vh; align-items: center; justify-content: center; padding: 16px; }
  .box { width: 100%; max-width: 340px; background: #181d25; border: 1px solid #2a313d; border-radius: 12px; padding: 20px; }
  h1 { font-size: 18px; margin: 0 0 6px; }
  h1 b { color: #4f8cff; }
  p { color: #8b95a7; font-size: 13px; margin: 0 0 14px; }
  input { width: 100%; background: #101418; border: 1px solid #2a313d; color: #e6e8ec; border-radius: 8px;
          padding: 9px 10px; font-size: 15px; margin-bottom: 10px; }
  input:focus { outline: none; border-color: #4f8cff; }
  button { width: 100%; background: #2a4a80; color: #e6e8ec; border: 1px solid #4f8cff; border-radius: 8px;
           padding: 9px 12px; font-size: 15px; cursor: pointer; }
</style>
</head>
<body>
<div class="box">
  <h1>AIO<b>·</b>ST</h1>
  <p>Введите ключ доступа к дашборду</p>
  <form method="get" action="/">
    <input type="password" name="key" id="key" placeholder="Ключ доступа" autocomplete="off" autofocus>
    <button type="submit">Войти</button>
  </form>
</div>
</body>
</html>
""";

    private static readonly Dictionary<int, byte[]> IconCache = new();
    private static readonly object IconLock = new();

    /// <summary>Simple PNG icon (dark background + blue sensor curve), cached per size.</summary>
    public static byte[] GetIconPng(int size)
    {
        if (size <= 0) size = 192;
        lock (IconLock)
        {
            if (IconCache.TryGetValue(size, out var cached)) return cached;
            var bytes = BuildIconPng(size);
            IconCache[size] = bytes;
            return bytes;
        }
    }

    private static byte[] BuildIconPng(int size)
    {
        // 4-byte RGBA pixels, filter byte 0 per scanline
        var raw = new byte[size * (1 + size * 4)];
        var pts = new[] { (X: 0.14, Y: 0.64), (X: 0.34, Y: 0.40), (X: 0.50, Y: 0.58), (X: 0.66, Y: 0.30), (X: 0.86, Y: 0.48) };
        var half = Math.Max(1.5, size * 0.024);
        var dotR = Math.Max(2.0, size * 0.04);
        for (var y = 0; y < size; y++)
        {
            var row = y * (1 + size * 4);
            raw[row] = 0;
            for (var x = 0; x < size; x++)
            {
                var nx = (x + 0.5) / size;
                var ny = (y + 0.5) / size;
                double r = 16, g = 20, b = 24; // #101418
                // faint frame
                var frame = Math.Min(Math.Min(nx, 1 - nx), Math.Min(ny, 1 - ny));
                if (frame < 0.035)
                {
                    r = 42; g = 49; b = 61; // #2a313d
                }
                var dmin = double.MaxValue;
                for (var i = 0; i < pts.Length - 1; i++)
                {
                    var d = DistToSegment(nx, ny, pts[i].X, pts[i].Y, pts[i + 1].X, pts[i + 1].Y) * size;
                    if (d < dmin) dmin = d;
                }
                var endDx = (nx - pts[^1].X) * size;
                var endDy = (ny - pts[^1].Y) * size;
                var endD = Math.Sqrt(endDx * endDx + endDy * endDy);
                var cover = 0.0;
                if (dmin <= half) cover = 1.0;
                else if (dmin <= half + 1.0) cover = half + 1.0 - dmin;
                if (endD <= dotR) cover = 1.0;
                else if (endD <= dotR + 1.0) cover = Math.Max(cover, dotR + 1.0 - endD);
                if (cover > 0)
                {
                    if (cover > 1) cover = 1;
                    r = r + (79 - r) * cover;   // #4f8cff
                    g = g + (140 - g) * cover;
                    b = b + (255 - b) * cover;
                }
                var idx = row + 1 + x * 4;
                raw[idx] = (byte)Math.Clamp(Math.Round(r), 0, 255);
                raw[idx + 1] = (byte)Math.Clamp(Math.Round(g), 0, 255);
                raw[idx + 2] = (byte)Math.Clamp(Math.Round(b), 0, 255);
                raw[idx + 3] = 255;
            }
        }
        return EncodePng(size, size, raw);
    }

    private static double DistToSegment(double px, double py, double ax, double ay, double bx, double by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var len2 = dx * dx + dy * dy;
        var t = len2 <= 1e-12 ? 0 : ((px - ax) * dx + (py - ay) * dy) / len2;
        if (t < 0) t = 0;
        else if (t > 1) t = 1;
        var qx = ax + t * dx;
        var qy = ay + t * dy;
        var ex = px - qx;
        var ey = py - qy;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    private static byte[] EncodePng(int width, int height, byte[] raw)
    {
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
        var ihdr = new byte[13];
        WriteBe32(ihdr, 0, width);
        WriteBe32(ihdr, 4, height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        WriteChunk(ms, "IHDR", ihdr);
        byte[] compressed;
        using (var cm = new MemoryStream())
        {
            using (var z = new ZLibStream(cm, CompressionLevel.Optimal, leaveOpen: true))
                z.Write(raw, 0, raw.Length);
            compressed = cm.ToArray();
        }
        WriteChunk(ms, "IDAT", compressed);
        WriteChunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var len = new byte[4];
        WriteBe32(len, 0, data.Length);
        stream.Write(len, 0, 4);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes, 0, 4);
        stream.Write(data, 0, data.Length);
        var crc = new byte[4];
        WriteBe32(crc, 0, unchecked((int)Crc32(typeBytes, data)));
        stream.Write(crc, 0, 4);
    }

    private static void WriteBe32(byte[] buf, int offset, int value)
    {
        buf[offset] = (byte)(value >> 24);
        buf[offset + 1] = (byte)(value >> 16);
        buf[offset + 2] = (byte)(value >> 8);
        buf[offset + 3] = (byte)value;
    }

    private static uint Crc32(byte[] first, byte[] second)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var x in first) crc = CrcTable[(crc ^ x) & 0xFF] ^ (crc >> 8);
        foreach (var x in second) crc = CrcTable[(crc ^ x) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private const string Page = """
<!DOCTYPE html>
<html lang="ru">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<meta name="theme-color" content="#101418">
<meta name="mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-status-bar-style" content="black-translucent">
<meta name="apple-mobile-web-app-title" content="AIO-ST">
<link rel="manifest" href="/manifest.webmanifest">
<link rel="icon" type="image/png" sizes="192x192" href="/icon-192.png">
<link rel="apple-touch-icon" href="/icon-192.png">
<title>AIO-ST — мониторинг</title>
<style>
  :root { color-scheme: dark; }
  * { box-sizing: border-box; }
  body { margin: 0; background: #101418; color: #e6e8ec; font-family: 'Segoe UI', Arial, sans-serif; padding-bottom: env(safe-area-inset-bottom); }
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
  th { text-align: left; color: #8b95a7; font-weight: 500; padding: 6px 8px; border-bottom: 1px solid #2a313d; position: sticky; top: 0; background: #101418; }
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
  .card .head { display: flex; justify-content: space-between; align-items: center; gap: 8px; flex-wrap: wrap; }
  .card .name { font-size: 14px; font-weight: 600; min-width: 0; flex: 1 1 auto; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .card .drag { width: 22px; height: 22px; font-size: 15px; }
  .card .val { font-size: 16px; font-weight: 600; color: #4f8cff; font-variant-numeric: tabular-nums; white-space: nowrap; }
  .card .sub { color: #8b95a7; font-size: 12px; margin: 2px 0 6px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  canvas { display: block; width: 100%; height: 200px; }
  .card.single canvas { height: 300px; }
  .empty { color: #8b95a7; text-align: center; padding: 40px 10px; }
  .dragcell { width: 1%; padding-right: 0; }
  .drag { display: inline-flex; align-items: center; justify-content: center; width: 28px; height: 28px;
          border-radius: 6px; color: #8b95a7; cursor: grab; touch-action: none; user-select: none;
          -webkit-user-select: none; -webkit-touch-callout: none; font-size: 17px; line-height: 1; flex: none; }
  .drag:hover { color: #e6e8ec; background: #1d222b; }
  .drag:active { cursor: grabbing; }
  tr.dragging { opacity: .55; }
  tr.dragging td { background: #1d222b; border-bottom-color: #4f8cff; }
  .card.dragging { opacity: .55; border-color: #4f8cff; }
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
      <button id="resetOrder" title="Вернуть исходный порядок датчиков">Сбросить порядок</button>
    </div>
    <table>
      <thead><tr><th></th><th></th><th>Оборудование</th><th>Датчик</th><th style="text-align:right">Значение</th><th>Ед.</th><th></th></tr></thead>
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
var ORDER_KEY = 'aiost_dash_order';
var order = [];
try {
  var storedOrder = JSON.parse(localStorage.getItem(ORDER_KEY) || '[]');
  if (Array.isArray(storedOrder)) {
    order = storedOrder.filter(function (x) { return typeof x === 'string' && x.length > 0; });
  }
} catch (e) { order = []; }
var dragState = null;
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

// ---------- custom sensor order (persisted) ----------
function sensorId(s) { return s.id || (s.hw + '|' + s.name); }
function applyOrder(list) {
  if (!order.length) return list.slice();
  var pos = {};
  for (var i = 0; i < order.length; i++) pos[order[i]] = i;
  var picked = [], rest = [];
  for (var j = 0; j < list.length; j++) {
    var s = list[j];
    var id = sensorId(s);
    if (Object.prototype.hasOwnProperty.call(pos, id)) picked.push({ s: s, p: pos[id] });
    else rest.push(s);
  }
  picked.sort(function (a, b) { return a.p - b.p; });
  var out = [];
  for (var k = 0; k < picked.length; k++) out.push(picked[k].s);
  for (var m = 0; m < rest.length; m++) out.push(rest[m]);
  return out;
}
function saveOrder() {
  try {
    if (order.length) localStorage.setItem(ORDER_KEY, JSON.stringify(order));
    else localStorage.removeItem(ORDER_KEY);
  } catch (e) {}
}

// ---------- drag reorder (pointer events: mouse + touch + pen) ----------
function onDragMove(e) {
  if (!dragState) return;
  if (e.pointerId !== undefined && dragState.pointerId !== undefined && e.pointerId !== dragState.pointerId) return;
  if (e.cancelable) e.preventDefault();
  var y = e.clientY;
  var item = dragState.item;
  var container = dragState.container;
  var items = Array.prototype.slice.call(container.querySelectorAll(dragState.itemSelector));
  if (!items.length) return;
  var before = null;
  for (var i = 0; i < items.length; i++) {
    var r = items[i].getBoundingClientRect();
    if (y < r.top + r.height / 2) { before = items[i]; break; }
  }
  if (before === null) {
    if (item === items[items.length - 1]) return;
    container.appendChild(item);
  } else {
    if (before === item || item.nextElementSibling === before) return;
    container.insertBefore(item, before);
  }
}
function onDragEnd(e) {
  if (!dragState) return;
  if (e && e.pointerId !== undefined && dragState.pointerId !== undefined && e.pointerId !== dragState.pointerId) return;
  var st = dragState;
  dragState = null;
  document.removeEventListener('pointermove', onDragMove);
  document.removeEventListener('pointerup', onDragEnd);
  document.removeEventListener('pointercancel', onDragEnd);
  st.item.classList.remove('dragging');
  try { if (st.handle.releasePointerCapture) st.handle.releasePointerCapture(st.pointerId); } catch (err) {}
  if (st.onDrop) st.onDrop(st);
}
function startItemDrag(e, handle, container, itemSelector, onDrop) {
  if (e.pointerType === 'mouse' && e.button !== 0) return;
  var item = handle.closest('tr[data-row-id], .card[data-card-id]');
  if (!item || !container.contains(item)) return;
  if (e.cancelable) e.preventDefault();
  dragState = { pointerId: e.pointerId, handle: handle, item: item, container: container, itemSelector: itemSelector, onDrop: onDrop };
  item.classList.add('dragging');
  try { if (handle.setPointerCapture) handle.setPointerCapture(e.pointerId); } catch (err) {}
  document.addEventListener('pointermove', onDragMove, { passive: false });
  document.addEventListener('pointerup', onDragEnd);
  document.addEventListener('pointercancel', onDragEnd);
}

// ---------- sensor list ----------
function render() {
  if (view !== 'list' || dragState) return;
  var f = (q.value || '').trim().toLowerCase();
  var html = '';
  var list = applyOrder(last);
  for (var i = 0; i < list.length; i++) {
    var s = list[i];
    var id = sensorId(s);
    var sel = selected.indexOf(id) >= 0;
    var t = (s.hw + ' ' + s.name).toLowerCase();
    if (f && t.indexOf(f) < 0) continue;
    html += '<tr data-row-id="' + esc(id) + '">' +
      '<td class="act dragcell"><span class="drag" title="Перетащить" aria-label="Перетащить">⠿</span></td>' +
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
    card.setAttribute('data-card-id', id);
    var head = document.createElement('div');
    head.className = 'head';
    var dragHandle = document.createElement('span');
    dragHandle.className = 'drag';
    dragHandle.title = 'Перетащить';
    dragHandle.setAttribute('aria-label', 'Перетащить');
    dragHandle.textContent = '⠿';
    var nameEl = document.createElement('div');
    nameEl.className = 'name';
    var valEl = document.createElement('div');
    valEl.className = 'val';
    head.appendChild(dragHandle);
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

// ---------- drag reorder events ----------
var rowsEl = document.getElementById('rows');
rowsEl.addEventListener('pointerdown', function (e) {
  var h = e.target && e.target.closest ? e.target.closest('.drag') : null;
  if (!h || view !== 'list') return;
  startItemDrag(e, h, rowsEl, 'tr[data-row-id]', function () {
    var domIds = Array.prototype.map.call(rowsEl.querySelectorAll('tr[data-row-id]'), function (tr) {
      return tr.getAttribute('data-row-id');
    });
    var visible = {};
    for (var i = 0; i < domIds.length; i++) visible[domIds[i]] = true;
    var base = applyOrder(last);
    var baseIds = [];
    for (var j = 0; j < base.length; j++) baseIds.push(sensorId(base[j]));
    var next = [];
    var vi = 0;
    for (var k = 0; k < baseIds.length; k++) {
      if (visible[baseIds[k]]) { if (vi < domIds.length) next.push(domIds[vi++]); }
      else next.push(baseIds[k]);
    }
    while (vi < domIds.length) next.push(domIds[vi++]);
    order = dedupe(next);
    saveOrder();
    render();
  });
});
var chartsEl = document.getElementById('charts');
chartsEl.addEventListener('pointerdown', function (e) {
  var h = e.target && e.target.closest ? e.target.closest('.drag') : null;
  if (!h || view !== 'charts') return;
  startItemDrag(e, h, chartsEl, '.card[data-card-id]', function () {
    var domIds = Array.prototype.map.call(chartsEl.querySelectorAll('.card[data-card-id]'), function (c) {
      return c.getAttribute('data-card-id');
    });
    selected = dedupe(domIds);
    saveSelected();
    var byId = {};
    for (var i = 0; i < charts.length; i++) byId[charts[i].id] = charts[i];
    var next = [];
    for (var j = 0; j < selected.length; j++) if (byId[selected[j]]) next.push(byId[selected[j]]);
    charts = next;
    updateSelCount();
  });
});
document.getElementById('resetOrder').addEventListener('click', function () {
  order = [];
  saveOrder();
  render();
});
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
<script>
if ('serviceWorker' in navigator) {
  window.addEventListener('load', function () {
    navigator.serviceWorker.register('/sw.js', { scope: '/' }).catch(function () {});
  });
}
</script>
</body>
</html>
""";
}
