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

public class WebDashboardTests
{
    private const string Token = "s3cr3t-token";

    // ---------- WebDashboardAuth.IsAuthorized ----------

    [Theory]
    [InlineData("/")]
    [InlineData("/api/sensors")]
    [InlineData("/index.html")]
    public void EmptyToken_IsOpen(string path)
    {
        Assert.True(WebDashboardAuth.IsAuthorized(path, null, null));
        Assert.True(WebDashboardAuth.IsAuthorized(path, "", ""));
        Assert.True(WebDashboardAuth.IsAuthorized(path, "?key=whatever", "   "));
    }

    [Fact]
    public void TokenSet_ProtectedPaths_RequireKey()
    {
        Assert.False(WebDashboardAuth.IsAuthorized("/", "", Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/", null, Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/sensors", "", Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/index.html", "", Token));
    }

    [Fact]
    public void TokenSet_ValidQueryKey_IsAuthorized()
    {
        Assert.True(WebDashboardAuth.IsAuthorized("/", "?key=" + Token, Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/api/sensors", "?key=" + Token, Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/", "key=" + Token, Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/api/sensors", "?foo=1&key=" + Token + "&bar=2", Token));
    }

    [Fact]
    public void TokenSet_WrongOrMissingKey_IsDenied()
    {
        Assert.False(WebDashboardAuth.IsAuthorized("/", "?key=wrong", Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/sensors", "?key=", Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/sensors", "?key=" + Token + "x", Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/sensors", "?other=" + Token, Token));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/sensors", "?key=", Token, "other=1"));
    }

    [Fact]
    public void TokenSet_UrlEncodedKey_IsAuthorized()
    {
        const string token = "a b+c/d";
        var query = "?key=" + Uri.EscapeDataString(token);
        Assert.True(WebDashboardAuth.IsAuthorized("/", query, token));
        Assert.False(WebDashboardAuth.IsAuthorized("/", "?key=a%20b%2Bc%2Fd", "a b+c/dx"));
    }

    [Fact]
    public void TokenSet_Cookie_IsAuthorized()
    {
        Assert.True(WebDashboardAuth.IsAuthorized("/", "", Token, "aiost_key=" + Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/api/sensors", "", Token, "foo=1; aiost_key=" + Token + "; bar=2"));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/sensors", "", Token, "aiost_key=wrong"));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/sensors", "", Token, "aiost_key="));
        Assert.False(WebDashboardAuth.IsAuthorized("/api/sensors", "", Token, "other=" + Token));
    }

    [Fact]
    public void TokenSet_UnprotectedPath_IsAllowed()
    {
        Assert.True(WebDashboardAuth.IsAuthorized("/favicon.ico", "", Token));
        Assert.True(WebDashboardAuth.IsAuthorized("/robots.txt", "", Token));
    }

    [Fact]
    public void CookieHeader_RoundTripsToken()
    {
        const string token = "abc123";
        var header = WebDashboardAuth.BuildCookieHeader(token);
        Assert.StartsWith("aiost_key=" + token, header);
        Assert.True(WebDashboardAuth.IsAuthorized("/api/sensors", "", token, header.Split(';')[0]));
    }

    // ---------- Local IP ----------

    [Fact]
    public void LocalIPv4_IsNullOrValidLanAddress()
    {
        var ip = WebDashboardService.GetLocalIPv4();
        if (string.IsNullOrEmpty(ip)) return;
        Assert.True(IPAddress.TryParse(ip, out var parsed));
        Assert.Equal(AddressFamily.InterNetwork, parsed!.AddressFamily);
        Assert.False(IPAddress.IsLoopback(parsed));
        var b = parsed.GetAddressBytes();
        Assert.False(b[0] == 169 && b[1] == 254);
    }

    // ---------- Live HTTP probe ----------

    private sealed class FakeSensors : ISensorService
    {
        public void Open() { }
        public void Update() { }
        public IReadOnlyList<SensorItem> GetAll() => new[]
        {
            new SensorItem { Hardware = "CPU", Name = "CPU Package", Kind = SensorKind.Temperature, Value = 42.5, Unit = "°C", Min = 30, Max = 50 }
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

    [Fact]
    public async Task Http_OpenAccess_ReturnsPayloadWithIpAndCount()
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(new FakeSensors(), port);
        if (!svc.Start()) return; // no permission to listen at all — skip live part

        using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/") };
        var json = await http.GetStringAsync("/api/sensors");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.True(root.TryGetProperty("ip", out _), "payload must contain ip");
        Assert.True(root.TryGetProperty("ips", out var ips));
        Assert.Equal(JsonValueKind.Array, ips.ValueKind);
        Assert.Equal(1, root.GetProperty("count").GetInt32());

        var html = await http.GetStringAsync("/");
        Assert.Contains("AIO", html);
    }

    [Fact]
    public async Task Http_WithToken_ForbidsWithoutKey_AllowsWithKeyAndSetsCookie()
    {
        var port = GetFreePort();
        using var svc = new WebDashboardService(new FakeSensors(), port, Token);
        if (!svc.Start()) return;

        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        using var http = new HttpClient(handler) { BaseAddress = new Uri($"http://localhost:{port}/") };

        var noKey = await http.GetAsync("/api/sensors");
        Assert.Equal(HttpStatusCode.Forbidden, noKey.StatusCode);
        var noKeyPage = await http.GetAsync("/");
        Assert.Equal(HttpStatusCode.Forbidden, noKeyPage.StatusCode);

        var withKey = await http.GetAsync("/api/sensors?key=" + Token);
        Assert.Equal(HttpStatusCode.OK, withKey.StatusCode);
        var json = await withKey.Content.ReadAsStringAsync();
        Assert.Contains("\"count\":1", json);

        var page = await http.GetAsync("/?key=" + Token);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.True(page.Headers.TryGetValues("Set-Cookie", out var cookies));
        var cookie = cookies.First();
        Assert.Contains("aiost_key=" + Token, cookie);

        using var cookieReq = new HttpRequestMessage(HttpMethod.Get, "/api/sensors");
        cookieReq.Headers.Add("Cookie", cookie.Split(';')[0]);
        var cookieResp = await http.SendAsync(cookieReq);
        Assert.Equal(HttpStatusCode.OK, cookieResp.StatusCode);
    }
}
