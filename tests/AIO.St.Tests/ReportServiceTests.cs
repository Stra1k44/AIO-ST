using System;
using System.Collections.Generic;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class ReportServiceTests
{
    private static ReportData SampleData()
    {
        return new ReportData
        {
            Generated = new DateTime(2026, 1, 2, 3, 4, 5),
            Hardware = new HardwareInfo
            {
                BoardManufacturer = "TestBoard",
                BoardProduct = "X99-Test",
                BiosVersion = "1.0",
                BiosDate = "2026-01-01",
                CpuName = "Test CPU 8 cores",
                CpuCores = 8,
                CpuThreads = 16,
                RamTotalGb = 32,
                RamModules = "BANK0: 16 GB Test",
                Disks = "TestDisk 1TB (SATA, 932 GB)",
                Gpus = "Test GPU (driver 1.0)",
                OsCaption = "Windows 11 Test",
                OsBuild = "26100",
                HostName = "TEST-HOST",
            },
            Smart = new List<SmartInfo>
            {
                new()
                {
                    Model = "TestDisk 1TB",
                    MediaType = "SSD",
                    SizeGb = 932,
                    Health = "OK",
                    PowerOnHours = 1234,
                    Wear = 5,
                    ReadErrors = 0,
                    WriteErrors = 0,
                    TemperatureC = 41,
                },
            },
            Events = new EventSummary
            {
                TotalErrors = 1,
                TotalWarnings = 2,
                TopProviders = new List<string> { "WHEA: 1" },
                Items = new List<EventItem>
                {
                    new()
                    {
                        Time = new DateTime(2026, 1, 2, 3, 0, 0),
                        Provider = "WHEA",
                        Id = 17,
                        Level = 1,
                        Message = "Test error message",
                    },
                },
            },
            Stress = new List<object>
            {
                new StressResult
                {
                    Kind = StressKind.Cpu,
                    Duration = TimeSpan.FromSeconds(10),
                    Errors = 0,
                    MinTempC = 40.5,
                    MaxTempC = 61.2,
                    AvgTempC = 55.1,
                    AvgCpuLoadPct = 99.5,
                    AvgCpuClockMhz = 3900,
                    Summary = "CPU: 100% load, 55.1C avg, 0 errors",
                    Samples = new List<StressSample>(),
                },
            },
            Benchmarks = new List<object>
            {
                new BenchmarkResult
                {
                    Name = "CPU single-thread",
                    Score = 1234.5,
                    Unit = "Mops",
                    Details = "1 поток(ов), 0.70 с",
                },
            },
            Verdict = new List<string>
            {
                "Диск: TestDisk 1TB — OK, износ 5%, 1234 ч",
                "<script>alert('xss')</script>",
            },
        };
    }

    [Fact]
    public void BuildHtml_Contains_Required_Title_And_Sections()
    {
        IReportService service = new ReportService();
        var html = service.BuildHtml(SampleData());

        Assert.False(string.IsNullOrWhiteSpace(html));
        Assert.Contains("<title>AIO-ST Report</title>", html);
        Assert.Contains("Hardware", html);
        Assert.Contains("SMART", html);
        Assert.Contains("Verdict", html);
        Assert.Contains("TEST-HOST", html);
        Assert.Contains("TestDisk 1TB", html);
    }

    [Fact]
    public void BuildHtml_Escapes_Script_Tags()
    {
        IReportService service = new ReportService();
        var html = service.BuildHtml(SampleData());

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public void BuildHtml_Is_SelfContained_Without_External_Resources_Or_Js()
    {
        IReportService service = new ReportService();
        var html = service.BuildHtml(SampleData());

        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("http://", html);
        Assert.DoesNotContain("https://", html);
        Assert.Contains("<style", html);
    }

    [Fact]
    public void SaveHtml_Writes_File_To_Disk()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aio-st-test-report-" + Guid.NewGuid().ToString("N") + ".html");
        try
        {
            IReportService service = new ReportService();
            service.SaveHtml(SampleData(), path);
            Assert.True(System.IO.File.Exists(path));
            var text = System.IO.File.ReadAllText(path);
            Assert.Contains("<title>AIO-ST Report</title>", text);
        }
        finally
        {
            try
            {
                if (System.IO.File.Exists(path))
                {
                    System.IO.File.Delete(path);
                }
            }
            catch
            {
                // временный файл — не критично
            }
        }
    }
}
