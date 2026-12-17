using System.Text.Json;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class DriversTests
{
    private static HardwareInfo Hw(string drivers = "") => new()
    {
        CpuName = "Test CPU",
        CpuCores = 4,
        CpuThreads = 8,
        RamTotalGb = 16,
        Drivers = drivers,
    };

    [Fact]
    public void BuildHtml_WithDrivers_ContainsDriversSection()
    {
        var report = new ReportData
        {
            Hardware = Hw("Test GPU | 31.0.15.3699 | NVIDIA | 2024-01-15; Test NIC | 1.2.3.4 | Intel | 2023-11-02"),
        };

        string html = new ReportService().BuildHtml(report);

        Assert.Contains("Драйверы", html);
        Assert.Contains("id=\"drivers\"", html);
        Assert.Contains("Test GPU", html);
        Assert.Contains("31.0.15.3699", html);
        Assert.Contains("NVIDIA", html);
        Assert.Contains("2024-01-15", html);
        Assert.Contains("Поставщик", html);
    }

    [Fact]
    public void BuildHtml_WithDrivers_EscapesHtml()
    {
        var report = new ReportData
        {
            Hardware = Hw("Bad <script>alert(1)</script> | 1.0 | <b>Vendor</b> | 2024-01-15"),
        };

        string html = new ReportService().BuildHtml(report);

        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public void BuildHtml_WithoutDrivers_DoesNotThrow_AndShowsNoData()
    {
        string html = new ReportService().BuildHtml(new ReportData { Hardware = new HardwareInfo() });

        Assert.Contains("Драйверы", html);
        Assert.Contains("нет данных", html);
    }

    [Fact]
    public void BuildMarkdown_WithDrivers_ContainsDriversSection()
    {
        var report = new ReportData
        {
            Hardware = Hw("Test GPU | 31.0.15.3699 | NVIDIA | 2024-01-15; Test NIC | 1.2.3.4 | Intel | 2023-11-02"),
        };

        string md = new AiReportBuilder().BuildMarkdown(report);

        Assert.Contains("## Драйверы", md);
        Assert.Contains("Test GPU", md);
        Assert.Contains("31.0.15.3699", md);
        Assert.Contains("NVIDIA", md);
        Assert.Contains("2024-01-15", md);
    }

    [Fact]
    public void BuildMarkdown_WithoutDrivers_DoesNotThrow()
    {
        string md = new AiReportBuilder().BuildMarkdown(new ReportData { Hardware = new HardwareInfo() });

        Assert.Contains("## Драйверы", md);
        Assert.Contains("Нет данных", md);
    }

    [Fact]
    public void BuildJson_WithDrivers_ContainsHardwareDrivers()
    {
        var report = new ReportData
        {
            Hardware = Hw("Test GPU | 31.0.15.3699 | NVIDIA | 2024-01-15"),
        };

        string json = new AiReportBuilder().BuildJson(report);

        using var doc = JsonDocument.Parse(json);
        var hw = doc.RootElement.GetProperty("hardware");
        Assert.Contains("Test GPU", hw.GetProperty("drivers").GetString());
        Assert.Contains("31.0.15.3699", hw.GetProperty("drivers").GetString());
    }

    [Fact]
    public void Collect_DoesNotThrow_AndReturnsDriversString()
    {
        var info = new HardwareCollector().Collect();

        Assert.NotNull(info);
        Assert.NotNull(info.Drivers);
        // May be empty without WMI access, but when present each entry is pipe-separated.
        foreach (var entry in info.Drivers.Split(';'))
        {
            var trimmed = entry.Trim();
            if (trimmed.Length == 0) continue;
            Assert.Equal(4, trimmed.Split('|').Length);
        }
    }
}
