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

public class WebDashboardPwaTests
{
    private const string Token = "pwa-token-777";

    private sealed class FakeSensors : ISensorService
    {
        public void Open() { }
        public void Update() { }
        public IReadOnlyList<SensorItem> GetAll() => new[]
        {
            new SensorItem { Hardware = "CPU", Name = "CPU Package", Kind = SensorKind.Temperature, Value = 42.5, Unit = "°C", Min = 30, Max = 50 },
            new SensorItem { Hardware = "CPU", Name = "CPU Total", Kind = SensorKind.Load, Value = 12, Unit = "%", Min = 0, Max = 100 }
        };
        public SensorSnapshot GetSnapshot() => new();
        public IReadOnlyList<SensorSnapshot> GetHistory() => Array.Empty<SensorSnapshot>();
        public long UpdateCount => 1;
        public void Dispose() { }
    }

    private static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static HttpClient NewClient(int port)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        return new HttpClient(handler) { BaseAddress = new Uri($"http://localhost:{port}/") };
    }

    // ---------- auth for PWA assets ----------

    [Fact]
    public void PwaAssets_AreOpenEvenWithToken()
    {
        Assert.False(WebDashboardAuth.IsProtectedPath("/manifest.webmanifest"));
        Assert.False(WebDashboardAuth.IsProtectedPath("/sw.js"));
        Assert.False(WebDashboardAuth.IsProtectedPath("/icon-192.png"));
        Assert.False(WebDashboardAuth.IsProtectedPath("/icon-512.png"));
        Assert.True(WebDashboardAuth.IsAuthorized("/manifest.webmanifest", "", Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/sw.js", "", Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/icon-192.png", "", Token));
        // existing page + API remain protected
        Assert.False(WebDashboardAuth.IsAuthorized("/", "", Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/sensors", "", Token));
    }

    // ---------- manifest ----------

    [Fact]
    public async Task Manifest_Returns200_WithPwaFields()
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(new FakeSensors(), port);
        if (!svc.Start()) return;

        using var http = NewClient(port);
        var res = await http.GetAsync("/manifest.webmanifest");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("manifest+json", res.Content.Headers.ContentType?.MediaType ?? "");

        var json = await res.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("AIO-ST", root.GetProperty("name").GetString());
        Assert.Equal("AIO-ST", root.GetProperty("short_name").GetString());
        Assert.Equal("/", root.GetProperty("start_url").GetString());
        Assert.Equal("standalone", root.GetProperty("display").GetString());
        Assert.Equal("#101418", root.GetProperty("theme_color").GetString());
        Assert.Equal("#101418", root.GetProperty("background_color").GetString());

        var icons = root.GetProperty("icons");
        Assert.Equal(JsonValueKind.Array, icons.ValueKind);
        var sizes = icons.EnumerateArray().Select(i => i.GetProperty("sizes").GetString()).ToList();
        Assert.Contains("192x192", sizes);
        Assert.Contains("512x512", sizes);
        foreach (var icon in icons.EnumerateArray())
        {
            Assert.Equal("image/png", icon.GetProperty("type").GetString());
            Assert.StartsWith("/icon-", icon.GetProperty("src").GetString());
        }
    }

    // ---------- service worker ----------

    [Fact]
    public async Task ServiceWorker_Returns200_WithCacheAndNetworkFirstLogic()
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(new FakeSensors(), port);
        if (!svc.Start()) return;

        using var http = NewClient(port);
        var res = await http.GetAsync("/sw.js");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("javascript", res.Content.Headers.ContentType?.MediaType ?? "");

        var js = await res.Content.ReadAsStringAsync();
        Assert.Contains("addEventListener('install'", js);
        Assert.Contains("addEventListener('activate'", js);
        Assert.Contains("addEventListener('fetch'", js);
        Assert.Contains("caches.open", js);
        Assert.Contains("caches.match", js);
        Assert.Contains("/manifest.webmanifest", js);
        Assert.Contains("/api/", js);
        Assert.Contains("fetch(request)", js);
        Assert.Contains("offline", js, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("event.respondWith", js);
    }

    // ---------- HTML shell ----------

    [Fact]
    public async Task Html_HasManifestThemeColorAppleMetaAndSwRegistration()
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(new FakeSensors(), port);
        if (!svc.Start()) return;

        using var http = NewClient(port);
        var html = await http.GetStringAsync("/");
        Assert.Contains("<link rel=\"manifest\" href=\"/manifest.webmanifest\">", html);
        Assert.Contains("<meta name=\"theme-color\" content=\"#101418\">", html);
        Assert.Contains("apple-mobile-web-app-capable", html);
        Assert.Contains("viewport", html);
        Assert.Contains("serviceWorker", html);
        Assert.Contains("register('/sw.js'", html);
        Assert.Contains("/icon-192.png", html);
    }

    [Fact]
    public async Task Html_HasPointerDragReorder_AndPersistsOrderInLocalStorage()
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(new FakeSensors(), port);
        if (!svc.Start()) return;

        using var http = NewClient(port);
        var html = await http.GetStringAsync("/");
        // sensor list drag handle (pointer events work for mouse + touch)
        Assert.Contains("pointerdown", html);
        Assert.Contains("pointermove", html);
        Assert.Contains("pointerup", html);
        Assert.Contains("touch-action: none", html);
        Assert.Contains("data-row-id", html);
        Assert.Contains("startItemDrag", html);
        // order persisted
        Assert.Contains("ORDER_KEY = 'aiost_dash_order'", html);
        Assert.Contains("localStorage.getItem(ORDER_KEY)", html);
        Assert.Contains("localStorage.setItem(ORDER_KEY", html);
        Assert.Contains("localStorage.removeItem(ORDER_KEY)", html);
        Assert.Contains("applyOrder(last)", html);
        // reset button
        Assert.Contains("resetOrder", html);
        Assert.Contains("Сбросить порядок", html);
        // selected charts drag too
        Assert.Contains("data-card-id", html);
    }

    // ---------- icons ----------

    [Theory]
    [InlineData("/icon-192.png", 192)]
    [InlineData("/icon-512.png", 512)]
    public async Task Icon_ReturnsPng_WithExpectedDimensions(string path, int expectedSize)
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(new FakeSensors(), port);
        if (!svc.Start()) return;

        using var http = NewClient(port);
        var res = await http.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("image/png", res.Content.Headers.ContentType?.MediaType);

        var bytes = await res.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 100);
        var signature = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        Assert.Equal(signature, bytes.Take(8).ToArray());
        // IHDR width/height at offsets 16..23
        var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        Assert.Equal(expectedSize, width);
        Assert.Equal(expectedSize, height);
    }

    // ---------- token mode ----------

    [Fact]
    public async Task TokenSet_PwaAssetsPublic_AndRootShowsKeyPrompt()
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(new FakeSensors(), port, Token);
        if (!svc.Start()) return;

        using var http = NewClient(port);

        // manifest, sw, icons must work without key so the PWA can install and update
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/manifest.webmanifest")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/sw.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/icon-192.png")).StatusCode);

        // root without key: 403 HTML with a key entry form (PWA start_url "/")
        var root = await http.GetAsync("/");
        Assert.Equal(HttpStatusCode.Forbidden, root.StatusCode);
        Assert.Equal("text/html", root.Content.Headers.ContentType?.MediaType);
        var login = await root.Content.ReadAsStringAsync();
        Assert.Contains("<form", login);
        Assert.Contains("name=\"key\"", login);
        Assert.Contains("method=\"get\"", login);
        Assert.Contains("manifest.webmanifest", login);

        // API without key remains plain 403
        var api = await http.GetAsync("/api/sensors");
        Assert.Equal(HttpStatusCode.Forbidden, api.StatusCode);

        // opening with ?key= works and sets cookie
        var withKey = await http.GetAsync("/?key=" + Token);
        Assert.Equal(HttpStatusCode.OK, withKey.StatusCode);
        var html = await withKey.Content.ReadAsStringAsync();
        Assert.Contains("/manifest.webmanifest", html);
        Assert.Contains("register('/sw.js'", html);
        Assert.True(withKey.Headers.TryGetValues("Set-Cookie", out var cookies));
        Assert.Contains("aiost_key=" + Token, cookies.First());
    }
}
