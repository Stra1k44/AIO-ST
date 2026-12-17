using System;
using System.Collections.Generic;
using System.IO;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class PdfReportTests
{
    private static string TempPdfPath()
    {
        return Path.Combine(Path.GetTempPath(), "aio-st-test-pdf-" + Guid.NewGuid().ToString("N") + ".pdf");
    }

    private static void Cleanup(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // временный файл — не критично
        }
    }

    [Fact]
    public void SavePdf_Minimal_Data_Creates_Pdf_File_With_Header()
    {
        var path = TempPdfPath();
        try
        {
            var data = new ReportData
            {
                Generated = new DateTime(2026, 1, 2, 3, 4, 5),
                Hardware = new HardwareInfo { HostName = "TEST-HOST" },
            };

            ReportPdfService.SavePdf(data, path);

            Assert.True(File.Exists(path));
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length > 0);
            var header = System.Text.Encoding.ASCII.GetString(bytes, 0, Math.Min(5, bytes.Length));
            Assert.Equal("%PDF-", header);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void SavePdf_Empty_Data_Does_Not_Throw()
    {
        var path = TempPdfPath();
        try
        {
            ReportPdfService.SavePdf(new ReportData(), path);

            Assert.True(File.Exists(path));
            var bytes = File.ReadAllBytes(path);
            var header = System.Text.Encoding.ASCII.GetString(bytes, 0, Math.Min(5, bytes.Length));
            Assert.Equal("%PDF-", header);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void SavePdf_Full_Data_Does_Not_Throw_And_Produces_Pdf()
    {
        var path = TempPdfPath();
        try
        {
            var data = new ReportData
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
                    Devices = "Net | Test NIC | OK; Storage | Test Disk | OK",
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
                Verdict = new List<string>
                {
                    "Диск: TestDisk 1TB — OK, износ 5%, 1234 ч",
                    "События за 7 дн.: 1 ошибок, 2 предупреждений",
                },
            };

            ReportPdfService.SavePdf(data, path);

            Assert.True(File.Exists(path));
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length > 1000);
            var header = System.Text.Encoding.ASCII.GetString(bytes, 0, 5);
            Assert.Equal("%PDF-", header);
        }
        finally
        {
            Cleanup(path);
        }
    }
}
