using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class AiReportTests
{
    private static ReportData SampleData(int sampleCount = 5)
    {
        var samples = new List<StressSample>();
        for (int i = 0; i < sampleCount; i++)
        {
            samples.Add(new StressSample
            {
                Seconds = i * 0.5,
                CpuLoadPct = 98,
                CpuTempC = 60.1 + i * 0.1,
                CpuClockMhz = 4200,
                CpuPowerW = 65,
                GpuLoadPct = 10,
                GpuTempC = 45,
                RamUsedPct = 40,
                ThroughputMbps = 0,
            });
        }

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
                        Message = "bad | pipe in message",
                    },
                },
            },
            Stress = new List<object>
            {
                new StressResult
                {
                    Kind = StressKind.Cpu,
                    Duration = TimeSpan.FromSeconds(sampleCount * 0.5),
                    Errors = 0,
                    MinTempC = 60.1,
                    AvgTempC = 60.3,
                    MaxTempC = 60.5,
                    AvgCpuLoadPct = 98,
                    AvgCpuClockMhz = 4200,
                    ThroughputAvg = 0,
                    ThroughputUnit = "",
                    StoppedByTemperature = false,
                    Summary = "CPU: 100% load, 60.3C avg, 0 errors",
                    Samples = samples,
                },
            },
            Benchmarks = new List<object>
            {
                new BenchmarkResult
                {
                    Name = "CPU single",
                    Score = 1234.5,
                    Unit = "Mops",
                    Details = "1 thread",
                },
            },
            Verdict = new List<string> { "CPU: OK" },
        };
    }

    [Fact]
    public void BuildMarkdown_ContainsRequiredSections_AndEscapesPipes()
    {
        var builder = new AiReportBuilder();
        string md = builder.BuildMarkdown(SampleData());

        Assert.Contains("# AIO-ST Diagnostic Report", md);
        Assert.Contains("ai-instructions", md);
        Assert.Contains("## Система", md);
        Assert.Contains("## SMART", md);
        Assert.Contains("## Журнал", md);
        Assert.Contains("## Стресс", md);
        Assert.Contains("## Бенчмарк", md);
        Assert.Contains("## Недоступные данные", md);
        Assert.Contains("All-in-One Stress Test", md);

        // Pipe inside an event message must be escaped inside the Markdown table cell.
        Assert.Contains("bad \\| pipe in message", md);
        Assert.DoesNotContain("| bad | pipe", md);

        // Tables and key data are present.
        Assert.Contains("TEST-HOST", md);
        Assert.Contains("TestDisk 1TB", md);
        Assert.Contains("CPU: 100% load", md);
        Assert.Contains("CPU single", md);
        Assert.Contains("t=0.0s 60.1°C 98% 4200MHz", md);
    }

    [Fact]
    public void BuildMarkdown_TimeSeries_IsLimitedTo40Points()
    {
        var builder = new AiReportBuilder();
        string md = builder.BuildMarkdown(SampleData(sampleCount: 100));

        int points = 0;
        int idx = 0;
        while ((idx = md.IndexOf("t=", idx, StringComparison.Ordinal)) >= 0)
        {
            points++;
            idx += 2;
        }

        Assert.True(points <= 40, $"Expected <= 40 time series points, got {points}");
        Assert.True(points >= 1, "Expected at least one time series point");
    }

    [Fact]
    public void BuildMarkdown_NullFields_DoNotThrow()
    {
        var builder = new AiReportBuilder();
        var data = new ReportData
        {
            Hardware = null!,
            Smart = null!,
            Events = null!,
            Stress = null!,
            Benchmarks = null!,
            Verdict = null!,
        };

        string md = builder.BuildMarkdown(data);
        Assert.Contains("# AIO-ST Diagnostic Report", md);
        Assert.Contains("## Система", md);
        Assert.Contains("## SMART", md);
        Assert.Contains("## Журнал", md);
        Assert.Contains("## Стресс", md);
        Assert.Contains("## Бенчмарк", md);

        // Null items inside lists must also be tolerated.
        var mixed = SampleData();
        mixed.Smart.Add(null!);
        mixed.Events.Items.Add(null!);
        mixed.Events.TopProviders.Add(null!);
        mixed.Stress.Add(null!);
        mixed.Benchmarks.Add(null!);
        string md2 = builder.BuildMarkdown(mixed);
        Assert.Contains("## SMART", md2);

        // Completely null report must not throw either.
        string md3 = builder.BuildMarkdown(null!);
        Assert.Contains("# AIO-ST Diagnostic Report", md3);
    }

    [Fact]
    public void BuildJson_IsValid_AndContainsMainSections()
    {
        var builder = new AiReportBuilder();
        string json = builder.BuildJson(SampleData());

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        Assert.Equal("AIO-ST", root.GetProperty("app").GetString());
        Assert.True(root.TryGetProperty("hardware", out var hardware));
        Assert.Equal("TEST-HOST", hardware.GetProperty("hostName").GetString());
        Assert.True(root.TryGetProperty("smart", out var smart));
        Assert.Equal(JsonValueKind.Array, smart.ValueKind);
        Assert.Equal(1, smart.GetArrayLength());
        Assert.True(root.TryGetProperty("events", out var events));
        Assert.Equal(1, events.GetProperty("totalErrors").GetInt32());
        Assert.True(root.TryGetProperty("stress", out var stress));
        Assert.Equal(1, stress.GetArrayLength());
        var st = stress[0];
        Assert.Equal(0, st.GetProperty("errors").GetInt32());
        Assert.True(st.TryGetProperty("samples", out var samples));
        Assert.Equal(5, samples.GetArrayLength());
        Assert.True(root.TryGetProperty("benchmarks", out var benchmarks));
        Assert.Equal(1, benchmarks.GetArrayLength());

        // Null-heavy report still produces valid JSON.
        string jsonNull = builder.BuildJson(new ReportData
        {
            Hardware = null!,
            Smart = null!,
            Events = null!,
            Stress = null!,
            Benchmarks = null!,
        });
        using var doc2 = JsonDocument.Parse(jsonNull);
        Assert.Equal("AIO-ST", doc2.RootElement.GetProperty("app").GetString());
    }

    [Fact]
    public void Save_Markdown_CreatesFile_WithMarkdown()
    {
        var builder = new AiReportBuilder();
        string dir = Path.Combine(Path.GetTempPath(), "aio-st-tests-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "ai-report.md");

        try
        {
            builder.Save(SampleData(), path);

            Assert.True(File.Exists(path));
            string text = File.ReadAllText(path);
            Assert.Contains("# AIO-ST Diagnostic Report", text);
            Assert.Contains("## Система", text);
            Assert.Contains("bad \\| pipe in message", text);

            string jsonPath = Path.Combine(dir, "ai-report.json");
            builder.Save(SampleData(), jsonPath);
            Assert.True(File.Exists(jsonPath));
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            Assert.Equal("AIO-ST", doc.RootElement.GetProperty("app").GetString());
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }
}
