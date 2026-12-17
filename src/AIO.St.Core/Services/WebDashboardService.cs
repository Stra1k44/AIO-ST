using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AIO.St.Core.Services;

/// <summary>
/// Small LAN web dashboard (AIDA64 RemoteSensor-style):
///   GET /            — dark HTML page with live sensors (auto-refresh every 2 s)
///   GET /api/sensors — JSON { time, count, sensors: [{ hw, name, kind, value, unit, min, max }] }
/// Listens on http://+:{port}/ (needs admin/urlacl — the app runs elevated).
/// </summary>
public sealed class WebDashboardService : IDisposable
{
    private readonly ISensorService _sensors;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;

    public int Port { get; }
    public bool IsRunning => _listener?.IsListening == true;

    public WebDashboardService(ISensorService sensors, int port)
    {
        _sensors = sensors;
        Port = port;
    }

    public bool Start()
    {
        try
        {
            if (IsRunning) return true;

            var listener = new HttpListener();
            listener.Prefixes.Add("http://+:" + Port + "/");
            listener.Start();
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

        return new
        {
            time = DateTimeOffset.Now.ToString("HH:mm:ss"),
            count = items.Count,
            sensors = items
        };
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
function esc(x) { return String(x).replace(/[&<>"]/g, function (c) { return ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'})[c]; }); }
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
