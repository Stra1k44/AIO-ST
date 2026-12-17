using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class PnpTests
{
    private static HardwareInfo Hw(string devices = "", string problemDevices = "") => new()
    {
        CpuName = "Test CPU",
        CpuCores = 4,
        CpuThreads = 8,
        RamTotalGb = 16,
        Devices = devices,
        ProblemDevices = problemDevices,
    };

    private static SmartInfo GoodDisk() => new()
    {
        Model = "Test SSD",
        MediaType = "NVMe",
        SizeGb = 500,
        Health = "OK",
        PowerOnHours = 1200,
        Wear = 10,
        ReadErrors = 0,
        WriteErrors = 0,
        TemperatureC = 35,
    };

    private static EventSummary CleanEvents() => new()
    {
        TotalErrors = 1,
        TotalWarnings = 2,
        TopProviders = new List<string> { "Kernel-General: 1" },
    };

    [Fact]
    public void Verdict_ProblemDevices_YieldsWarning()
    {
        var svc = new VerdictService();
        var hw = Hw(
            devices: "Display | Test GPU | OK; Net | Test NIC | Error",
            problemDevices: "Display | Test GPU | 22; Net | Test NIC | 10; USB | Broken Hub | 43; HIDClass | Extra | 28");

        var items = svc.Evaluate(hw, new List<SmartInfo> { GoodDisk() }, CleanEvents(), null, null, null);

        var item = Assert.Single(items.Where(i => i.Area == VerdictService.AreaDevices));
        Assert.Equal(VerdictStatus.Warning, item.Status);
        Assert.Equal("Проблемные устройства", item.Title);
        Assert.Contains("Test GPU", item.Detail);
        Assert.Contains("22", item.Detail);
        Assert.Contains("Test NIC", item.Detail);
        Assert.Contains("43", item.Detail);
        Assert.DoesNotContain("Extra", item.Detail); // only first 3 entries
    }

    [Fact]
    public void Verdict_NoProblemDevices_DoesNotCreateDeviceItem()
    {
        var svc = new VerdictService();
        var hw = Hw(devices: "Display | Test GPU | OK");

        var items = svc.Evaluate(hw, new List<SmartInfo> { GoodDisk() }, CleanEvents(), null, null, null);

        Assert.DoesNotContain(items, i => i.Area == VerdictService.AreaDevices);
    }

    [Fact]
    public void BuildHtml_WithDevices_ContainsDevicesSection()
    {
        var report = new ReportData
        {
            Hardware = Hw(
                devices: "Display | Test GPU | OK; Net | Test NIC | Error",
                problemDevices: "Net | Test NIC | 10"),
        };

        string html = new ReportService().BuildHtml(report);

        Assert.Contains("Устройства (PnP)", html);
        Assert.Contains("Test GPU", html);
        Assert.Contains("Test NIC", html);
        Assert.Contains("Код ошибки", html);
    }

    [Fact]
    public void BuildHtml_WithoutDevices_DoesNotThrow_AndShowsNoData()
    {
        string html = new ReportService().BuildHtml(new ReportData { Hardware = new HardwareInfo() });

        Assert.Contains("Устройства (PnP)", html);
        Assert.Contains("нет данных", html);
    }

    [Fact]
    public void BuildMarkdown_WithDevices_ContainsDevicesSection()
    {
        var report = new ReportData
        {
            Hardware = Hw(
                devices: "Display | Test GPU | OK; Net | Test NIC | Error",
                problemDevices: "Net | Test NIC | 10"),
        };

        string md = new AiReportBuilder().BuildMarkdown(report);

        Assert.Contains("## Устройства", md);
        Assert.Contains("Test GPU", md);
        Assert.Contains("Проблемные устройства:", md);
        Assert.Contains("Test NIC", md);
        Assert.Contains("10", md);
    }

    [Fact]
    public void BuildJson_WithDevices_ContainsHardwareDevices()
    {
        var report = new ReportData
        {
            Hardware = Hw(
                devices: "Display | Test GPU | OK",
                problemDevices: "Display | Test GPU | 22"),
        };

        string json = new AiReportBuilder().BuildJson(report);

        using var doc = JsonDocument.Parse(json);
        var hw = doc.RootElement.GetProperty("hardware");
        Assert.Contains("Test GPU", hw.GetProperty("devices").GetString());
        Assert.Contains("22", hw.GetProperty("problemDevices").GetString());
        Assert.True(doc.RootElement.TryGetProperty("stress", out _));
    }
}
