using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class WebDashboardGraphTests
{
    private const string Token = "graph-token-42";

    private sealed class MutableSensors : ISensorService
    {
        public List<SensorItem> Items { get; } = new();
        public int GetAllCalls;

        public void Open() { }
        public void Update() { }
        public IReadOnlyList<SensorItem> GetAll()
        {
            GetAllCalls++;
            return Items.Select(Clone).ToList();
        }
        public SensorSnapshot GetSnapshot() => new();
        public IReadOnlyList<SensorSnapshot> GetHistory() => Array.Empty<SensorSnapshot>();
        public long UpdateCount => 1;
        public void Dispose() { }

        private static SensorItem Clone(SensorItem s) => new()
        {
            Hardware = s.Hardware,
            Name = s.Name,
            Kind = s.Kind,
            Value = s.Value,
            Unit = s.Unit,
            Min = s.Min,
            Max = s.Max
        };
    }

    private static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static HttpClient NewClient(int port, bool useCookies = false)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = useCookies };
        return new HttpClient(handler) { BaseAddress = new Uri($"http://localhost:{port}/") };
    }

    private static MutableSensors TwoSensors()
    {
        var s = new MutableSensors();
        s.Items.Add(new SensorItem { Hardware = "CPU", Name = "CPU Package", Kind = SensorKind.Temperature, Value = 40, Unit = "°C" });
        s.Items.Add(new SensorItem { Hardware = "CPU", Name = "CPU Total", Kind = SensorKind.Load, Value = 10, Unit = "%" });
        return s;
    }

    // ---------- Auth ----------

    [Fact]
    public void Auth_HistoryPath_IsProtected_AndAcceptsKeyOrCookie()
    {
        Assert.True(WebDashboardAuth.IsProtectedPath("/api/history"));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/history", "", Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/history", "?ids=a%7Cb&points=600", Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/history", "?key=wrong", Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/api/history", "?key=" + Token + "&ids=a%7Cb&points=600", Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/api/history", "", Token, "aiost_key=" + Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/api/history", "?ids=x", "")); // open when no token
    }

    [Fact]
    public async Task Http_History_WithToken_ForbidsWithoutKey_AllowsWithKeyAndCookie()
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(TwoSensors(), port, Token);
        if (!svc.Start()) return; // no permission to listen — skip live part

        svc.RecordSample();
        using var http = NewClient(port);

        var noKey = await http.GetAsync("/api/history");
        Assert.Equal(HttpStatusCode.Forbidden, noKey.StatusCode);
        var wrongKey = await http.GetAsync("/api/history?key=wrong");
        Assert.Equal(HttpStatusCode.Forbidden, wrongKey.StatusCode);

        var withKey = await http.GetAsync("/api/history?key=" + Token);
        Assert.Equal(HttpStatusCode.OK, withKey.StatusCode);
        using (var doc = JsonDocument.Parse(await withKey.Content.ReadAsStringAsync()))
        {
            Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
            Assert.Equal(2, doc.RootElement.GetArrayLength());
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/history");
        req.Headers.Add("Cookie", "aiost_key=" + Token);
        var cookieResp = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, cookieResp.StatusCode);
    }

    // ---------- History buffer ----------

    [Fact]
    public async Task History_ReturnsSeries_ForRequestedIds_WithEncodedSensorId()
    {
        var port = GetFreePort();
        var sensors = TwoSensors();
        using var svc = new WebDashboardService(sensors, port);
        if (!svc.Start()) return;

        sensors.Items[0].Value = 41.5;
        svc.RecordSample();
        sensors.Items[0].Value = 42.5;
        svc.RecordSample();
        sensors.Items[0].Value = 43.5;
        svc.RecordSample();

        using var http = NewClient(port);
        var id = WebDashboardService.BuildSensorId("CPU", "CPU Package");
        Assert.Equal("CPU|CPU Package", id);
        var ids = Uri.EscapeDataString(id) + "," + Uri.EscapeDataString("CPU|CPU Total");
        var res = await http.GetAsync($"/api/history?ids={ids}&points=600");
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var arr = doc.RootElement;
        Assert.Equal(JsonValueKind.Array, arr.ValueKind);
        Assert.Equal(2, arr.GetArrayLength());

        var first = arr[0];
        Assert.Equal("CPU|CPU Package", first.GetProperty("id").GetString());
        Assert.Equal("CPU", first.GetProperty("hw").GetString());
        Assert.Equal("CPU Package", first.GetProperty("name").GetString());
        Assert.Equal("°C", first.GetProperty("unit").GetString());
        var series = first.GetProperty("series");
        Assert.Equal(JsonValueKind.Array, series.ValueKind);
        Assert.True(series.GetArrayLength() >= 3);

        // points are [t, v] pairs with t increasing and recorded values in order
        long prevT = long.MinValue;
        foreach (var p in series.EnumerateArray())
        {
            Assert.Equal(2, p.GetArrayLength());
            long t = p[0].GetInt64();
            Assert.True(t > prevT, "timestamps must increase");
            prevT = t;
            Assert.Equal(JsonValueKind.Number, p[1].ValueKind);
        }
        var values = series.EnumerateArray().Select(p => p[1].GetDouble()).ToList();
        // recorded values must appear in order (background 1 s tick may interleave extra samples)
        var pos = -1;
        foreach (var expected in new[] { 41.5, 42.5, 43.5 })
        {
            var found = values.FindIndex(pos + 1, v => Math.Abs(v - expected) < 0.001);
            Assert.True(found > pos, $"series must contain recorded value {expected} in order");
            pos = found;
        }

        var second = arr[1];
        Assert.Equal("CPU|CPU Total", second.GetProperty("id").GetString());
        Assert.Equal("%", second.GetProperty("unit").GetString());
        Assert.True(second.GetProperty("series").GetArrayLength() >= 3);
    }

    [Fact]
    public async Task History_RingBuffer_KeepsLast600Samples()
    {
        var sensors = TwoSensors();
        sensors.Items.Clear();
        sensors.Items.Add(new SensorItem { Hardware = "CPU", Name = "CPU Package", Kind = SensorKind.Temperature, Value = 0, Unit = "°C" });
        var port = GetFreePort();
        using var svc = new WebDashboardService(sensors, port);

        for (var i = 0; i < 650; i++)
        {
            sensors.Items[0].Value = i;
            svc.RecordSample();
        }

        if (!svc.Start()) return;
        using var http = NewClient(port);
        var json = await http.GetStringAsync("/api/history?ids=" + Uri.EscapeDataString("CPU|CPU Package") + "&points=600");
        using var doc = JsonDocument.Parse(json);
        var series = doc.RootElement[0].GetProperty("series");
        Assert.Equal(WebDashboardService.MaxHistoryPoints, series.GetArrayLength());
        Assert.Equal(649, series[series.GetArrayLength() - 1][1].GetDouble(), 3);
        Assert.True(series[0][1].GetDouble() >= 50, "oldest samples must be trimmed");
    }

    [Fact]
    public async Task History_PointsParam_LimitsReturnedSamples()
    {
        var sensors = TwoSensors();
        sensors.Items.Clear();
        sensors.Items.Add(new SensorItem { Hardware = "CPU", Name = "CPU Package", Kind = SensorKind.Temperature, Value = 0, Unit = "°C" });
        var port = GetFreePort();
        using var svc = new WebDashboardService(sensors, port);
        for (var i = 0; i < 10; i++)
        {
            sensors.Items[0].Value = i;
            svc.RecordSample();
        }
        if (!svc.Start()) return;

        using var http = NewClient(port);
        var ids = Uri.EscapeDataString("CPU|CPU Package");
        var json = await http.GetStringAsync($"/api/history?ids={ids}&points=2");
        using var doc = JsonDocument.Parse(json);
        var series = doc.RootElement[0].GetProperty("series");
        Assert.Equal(2, series.GetArrayLength());
        Assert.Equal(0, series[0][1].GetDouble(), 3);
        Assert.Equal(9, series[1][1].GetDouble(), 3);

        // default points = 600, garbage points falls back to 600, huge points clamps to 600
        var bad = await http.GetStringAsync($"/api/history?ids={ids}&points=abc");
        using var doc2 = JsonDocument.Parse(bad);
        Assert.True(doc2.RootElement[0].GetProperty("series").GetArrayLength() >= 10);
    }

    [Fact]
    public async Task History_Disambiguates_CollidingHwName_WithKindSuffix()
    {
        var port = GetFreePort();
        var sensors = new MutableSensors();
        sensors.Items.Add(new SensorItem { Hardware = "NVIDIA GeForce RTX 5060", Name = "GPU Core", Kind = SensorKind.Load, Value = 25, Unit = "%" });
        sensors.Items.Add(new SensorItem { Hardware = "NVIDIA GeForce RTX 5060", Name = "GPU Core", Kind = SensorKind.Temperature, Value = 55, Unit = "°C" });
        using var svc = new WebDashboardService(sensors, port);
        if (!svc.Start()) return;
        svc.RecordSample();

        using var http = NewClient(port);
        using (var sdoc = JsonDocument.Parse(await http.GetStringAsync("/api/sensors")))
        {
            var ids = sdoc.RootElement.GetProperty("sensors").EnumerateArray()
                .Select(e => e.GetProperty("id").GetString()).ToList();
            Assert.Equal(2, ids.Count);
            Assert.Equal("NVIDIA GeForce RTX 5060|GPU Core|Load", ids[0]);
            Assert.Equal("NVIDIA GeForce RTX 5060|GPU Core|Temperature", ids[1]);
        }

        using var hdoc = JsonDocument.Parse(await http.GetStringAsync("/api/history"));
        var arr = hdoc.RootElement;
        Assert.Equal(2, arr.GetArrayLength());
        var load = arr.EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "Load");
        var temp = arr.EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "Temperature");
        Assert.Equal("%", load.GetProperty("unit").GetString());
        Assert.Equal("°C", temp.GetProperty("unit").GetString());
        Assert.Equal(25, load.GetProperty("series")[0][1].GetDouble(), 3);
        Assert.Equal(55, temp.GetProperty("series")[0][1].GetDouble(), 3);
    }

    [Fact]
    public async Task History_RemovesSensors_ThatDisappear()
    {
        var sensors = TwoSensors();
        var port = GetFreePort();
        using var svc = new WebDashboardService(sensors, port);
        svc.RecordSample();
        Assert.Equal(2, svc.HistorySensorCount);

        sensors.Items.Clear();
        sensors.Items.Add(new SensorItem { Hardware = "GPU", Name = "GPU Core", Kind = SensorKind.Temperature, Value = 55, Unit = "°C" });
        svc.RecordSample();
        Assert.Equal(1, svc.HistorySensorCount);

        if (!svc.Start()) return;
        using var http = NewClient(port);
        var json = await http.GetStringAsync("/api/history");
        using var doc = JsonDocument.Parse(json);
        var ids = doc.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        Assert.Single(ids);
        Assert.Equal("GPU|GPU Core", ids[0]);
    }

    [Fact]
    public async Task History_Timer_SamplesAutomatically()
    {
        var sensors = TwoSensors();
        var port = GetFreePort();
        using var svc = new WebDashboardService(sensors, port);
        if (!svc.Start()) return;

        using var http = NewClient(port);
        var ids = Uri.EscapeDataString("CPU|CPU Package");
        var deadline = DateTime.UtcNow.AddSeconds(6);
        var count = 0;
        while (DateTime.UtcNow < deadline)
        {
            var json = await http.GetStringAsync($"/api/history?ids={ids}&points=600");
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.GetArrayLength() == 1)
                count = doc.RootElement[0].GetProperty("series").GetArrayLength();
            if (count >= 2) break;
            await Task.Delay(150);
        }
        Assert.True(count >= 2, $"expected >=2 automatically sampled points, got {count}");
    }

    [Fact]
    public void RecordSample_CallsSensorService()
    {
        var sensors = TwoSensors();
        var port = GetFreePort();
        using var svc = new WebDashboardService(sensors, port);
        svc.RecordSample();
        svc.RecordSample();
        Assert.Equal(2, sensors.GetAllCalls);
        Assert.Equal(2, svc.HistorySensorCount);
    }

    // ---------- HTML page ----------

    [Fact]
    public async Task HtmlPage_HasSensorPicker_Graphs_BackButton_AndStaticAssets()
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(TwoSensors(), port);
        if (!svc.Start()) return;

        using var http = NewClient(port);
        var html = await http.GetStringAsync("/");
        Assert.Contains("AIO", html);
        Assert.Contains("createElement('canvas')", html);
        Assert.Contains("getContext('2d')", html);
        Assert.Contains("Назад", html);
        Assert.Contains("data-add", html);
        Assert.Contains("type=\"checkbox\"", html);
        Assert.Contains("localStorage", html);
        Assert.Contains("/api/history", html);
        Assert.Contains("auto-fit", html);
        Assert.Contains("minmax", html);
        Assert.Contains("← Назад", html);
    }
}
