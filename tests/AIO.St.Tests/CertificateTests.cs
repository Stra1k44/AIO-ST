using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class CertificateTests
{
    private static string TempPath(string prefix, string ext = ".pdf")
    {
        return Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N") + ext);
    }

    private static void Cleanup(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // временный файл — не критично
        }
    }

    private static ReportData SampleData(List<StressSample>? samples = null, bool withBenchmarks = false)
    {
        return new ReportData
        {
            Generated = new DateTime(2026, 1, 2, 3, 4, 5),
            Hardware = new HardwareInfo
            {
                HostName = "TEST-HOST",
                CpuName = "Test CPU 8 cores",
                CpuCores = 8,
                CpuThreads = 16,
                RamTotalGb = 32,
                Gpus = "Test GPU 8 GB",
                OsCaption = "Windows 11 Pro",
                OsBuild = "26100",
                BoardManufacturer = "TestBoard",
                BoardProduct = "X99-Test",
                Devices = "Net | Test NIC | OK",
            },
            Smart = new List<SmartInfo>
            {
                new() { Model = "TestDisk 1TB", MediaType = "SSD", SizeGb = 932, Health = "OK", PowerOnHours = 1234, Wear = 5, TemperatureC = 41 },
            },
            Events = new EventSummary { TotalErrors = 0, TotalWarnings = 0 },
            Stress = new List<object>
            {
                new StressResult
                {
                    Kind = StressKind.Cpu,
                    Duration = TimeSpan.FromSeconds(60),
                    Errors = 0,
                    MinTempC = 41.5,
                    MaxTempC = 72.4,
                    AvgTempC = 64.8,
                    AvgCpuLoadPct = 99.2,
                    Samples = samples ?? new List<StressSample>(),
                    Mode = StressMode.Normal,
                    LoadType = StressLoadType.Steady,
                    Summary = "CPU: 100% load, 64.8C avg, 0 errors",
                },
            },
            Benchmarks = withBenchmarks
                ? new List<object>
                {
                    new BenchmarkResult { Name = "CPU Multi", Score = 12345.6, Unit = "pts" },
                    new BenchmarkResult { Name = "Memory Copy", Score = 23456.7, Unit = "MB/s" },
                    new BenchmarkResult { Name = "Disk Seq Read", Score = 3456.8, Unit = "MB/s" },
                }
                : new List<object>(),
            Verdict = new List<string> { "Стресс CPU: ошибок 0, макс. температура 72.4°C" },
        };
    }

    private static List<StressSample> MakeSamples(int count = 12)
    {
        var list = new List<StressSample>();
        for (int i = 0; i < count; i++)
        {
            list.Add(new StressSample
            {
                Seconds = i * 5,
                CpuLoadPct = 99,
                CpuTempC = 45 + i * 2.1,
                GpuLoadPct = 95,
                GpuTempC = 40 + i * 1.4,
                CpuClockMhz = 3900,
            });
        }
        return list;
    }

    private static string Ascii(byte[] bytes, int max = 512 * 1024)
    {
        return Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, max));
    }

    private static int CountPdfPages(byte[] bytes)
    {
        string text = Ascii(bytes);
        int pages = Regex.Matches(text, @"/Type\s*/Page\b").Count;
        if (pages > 0) return pages;

        var m = Regex.Match(text, @"/Type\s*/Pages\b.*?/Count\s+(\d+)", RegexOptions.Singleline);
        if (m.Success && int.TryParse(m.Groups[1].Value, out int n)) return n;
        return 0;
    }

    private static int CountPdfImages(byte[] bytes)
    {
        string text = Ascii(bytes);
        return Regex.Matches(text, @"/Subtype\s*/Image\b").Count;
    }

    // ------------------------------------------------------------------ certificate

    [Fact]
    public void Certificate_Generates_Pdf_With_Header_And_Pages()
    {
        var path = TempPath("aio-st-cert");
        try
        {
            var data = SampleData(MakeSamples());

            CertificateService.SaveCertificate(data, path);

            Assert.True(File.Exists(path));
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length > 1000);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
            Assert.True(CountPdfPages(bytes) >= 2, "certificate PDF should have certificate page + appendix page");
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void Certificate_Empty_Data_Does_Not_Throw_And_Produces_Pdf()
    {
        var path = TempPath("aio-st-cert-empty");
        try
        {
            CertificateService.SaveCertificate(new ReportData(), path);

            Assert.True(File.Exists(path));
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length > 1000);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
            Assert.True(CountPdfPages(bytes) >= 2, "certificate PDF should have certificate page + appendix page");
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void Certificate_With_Stress_And_Benchmarks_Contains_Qr_Image()
    {
        var path = TempPath("aio-st-cert-full");
        try
        {
            var data = SampleData(MakeSamples(), withBenchmarks: true);

            CertificateService.SaveCertificate(data, path);

            var bytes = File.ReadAllBytes(path);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
            // QR-код встроен как изображение.
            Assert.True(CountPdfImages(bytes) >= 1, "certificate should embed QR image");
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void Certificate_Hash_Is_Deterministic_And_Changes_With_Data()
    {
        var data = SampleData(MakeSamples());
        string h1 = CertificateService.ComputeReportHash(data);
        string h2 = CertificateService.ComputeReportHash(data);

        Assert.Equal(64, h1.Length);
        Assert.Matches("^[0-9a-f]{64}$", h1);
        Assert.Equal(h1, h2);

        var changed = SampleData(MakeSamples());
        ((StressResult)changed.Stress[0]).MaxTempC = 99.9;
        string h3 = CertificateService.ComputeReportHash(changed);
        Assert.NotEqual(h1, h3);
    }

    [Fact]
    public void ShortHash_Is_First_16_Hex_Uppercase()
    {
        string hash = CertificateService.ComputeReportHash(new ReportData());
        string shortHash = CertificateService.ShortHash(hash);

        Assert.Equal(16, shortHash.Length);
        Assert.Equal(hash.Substring(0, 16).ToUpperInvariant(), shortHash);
    }

    // ------------------------------------------------------------------ charts

    [Fact]
    public void Temperature_Chart_Is_Rendered_As_Png_When_Samples_Have_Temps()
    {
        var data = SampleData(MakeSamples());
        var png = ReportChartRenderer.TryRenderTemperatureChart(data);

        Assert.NotNull(png);
        Assert.True(png!.Length > 1000);
        // PNG signature: 89 50 4E 47 0D 0A 1A 0A
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.AsSpan(0, 8).ToArray());
    }

    [Fact]
    public void Temperature_Chart_Is_Null_When_No_Samples()
    {
        Assert.Null(ReportChartRenderer.TryRenderTemperatureChart(new ReportData()));
        Assert.Null(ReportChartRenderer.TryRenderTemperatureChart(SampleData()));
    }

    [Fact]
    public void Benchmark_Chart_Is_Rendered_As_Png_When_Benchmarks_Present()
    {
        var data = SampleData(withBenchmarks: true);
        var png = ReportChartRenderer.TryRenderBenchmarkChart(data);

        Assert.NotNull(png);
        Assert.True(png!.Length > 1000);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.AsSpan(0, 8).ToArray());
    }

    [Fact]
    public void Benchmark_Chart_Is_Null_When_No_Benchmarks()
    {
        Assert.Null(ReportChartRenderer.TryRenderBenchmarkChart(new ReportData()));
        Assert.Null(ReportChartRenderer.TryRenderBenchmarkChart(SampleData()));
    }

    [Fact]
    public void Pdf_Report_With_Graph_Data_Contains_Image()
    {
        var path = TempPath("aio-st-pdf-chart");
        try
        {
            var data = SampleData(MakeSamples(), withBenchmarks: true);

            ReportPdfService.SavePdf(data, path);

            var bytes = File.ReadAllBytes(path);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
            Assert.True(CountPdfImages(bytes) >= 1, "PDF with charts should embed an image");
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void Pdf_Report_Without_Graph_Data_Has_No_Images()
    {
        var path = TempPath("aio-st-pdf-nochart");
        try
        {
            var data = new ReportData
            {
                Generated = new DateTime(2026, 1, 2, 3, 4, 5),
                Hardware = new HardwareInfo { HostName = "TEST-HOST" },
            };

            ReportPdfService.SavePdf(data, path);

            var bytes = File.ReadAllBytes(path);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
            Assert.Equal(0, CountPdfImages(bytes));
        }
        finally
        {
            Cleanup(path);
        }
    }
}
