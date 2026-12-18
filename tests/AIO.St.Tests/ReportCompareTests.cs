using System;
using System.Collections.Generic;
using System.IO;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class ReportCompareTests
{
    // Синтетические JSON в формате AiReportBuilder.BuildJson (camelCase).
    private const string JsonA = """
    {
      "generated": "2026-12-17T10:00:00",
      "app": "AIO-ST",
      "hardware": {
        "cpuName": "Intel Core i5-12400", "cpuCores": 6, "cpuThreads": 12,
        "ramTotalGb": 16, "ramModules": "2 x 8 GB", "disks": "Samsung 980 500GB",
        "gpus": "RTX 3060", "osCaption": "Windows 11 Pro", "osBuild": "22631",
        "hostName": "PC-A", "boardManufacturer": "ASUS", "boardProduct": "PRIME",
        "biosVersion": "2201", "biosDate": "2024-05-01"
      },
      "smart": [
        { "model": "Samsung 980", "health": "OK", "wear": 2, "temperatureC": 40, "powerOnHours": 100 }
      ],
      "events": { "totalErrors": 0, "totalWarnings": 0, "wheaErrors": 0, "topProviders": [], "groups": [], "items": [] },
      "stress": [
        { "kind": "Cpu", "durationSec": 60, "errors": 0, "minTempC": 40, "maxTempC": 70, "avgTempC": 60, "stoppedByTemperature": false, "samples": [] }
      ],
      "benchmarks": [ { "name": "CPU", "score": 1000, "unit": "pts", "details": "" } ],
      "verdictDetails": [
        { "area": "SMART", "status": "Ok", "title": "OK", "detail": "" },
        { "area": "Память", "status": "Ok", "title": "OK", "detail": "" }
      ]
    }
    """;

    private const string JsonB = """
    {
      "generated": "2026-12-17T12:30:00",
      "app": "AIO-ST",
      "hardware": {
        "cpuName": "AMD Ryzen 5 5600", "cpuCores": 6, "cpuThreads": 12,
        "ramTotalGb": 32, "ramModules": "2 x 16 GB", "disks": "Samsung 980 500GB",
        "gpus": "RTX 3060", "osCaption": "Windows 11 Pro", "osBuild": "26100",
        "hostName": "PC-A", "boardManufacturer": "ASUS", "boardProduct": "PRIME",
        "biosVersion": "2201", "biosDate": "2024-05-01"
      },
      "smart": [
        { "model": "Samsung 980", "health": "Warning", "wear": 3, "temperatureC": 45, "powerOnHours": 150 }
      ],
      "events": { "totalErrors": 0, "totalWarnings": 0, "wheaErrors": 0, "topProviders": [], "groups": [], "items": [] },
      "stress": [
        { "kind": "Cpu", "durationSec": 60, "errors": 2, "minTempC": 42, "maxTempC": 78, "avgTempC": 65, "stoppedByTemperature": false, "samples": [] }
      ],
      "benchmarks": [ { "name": "CPU", "score": 1100, "unit": "pts", "details": "" } ],
      "verdictDetails": [
        { "area": "SMART", "status": "Ok", "title": "OK", "detail": "" },
        { "area": "Память", "status": "Warning", "title": "Warning", "detail": "ошибки" }
      ]
    }
    """;

    private static CompareRow Row(CompareResult result, string section, string name)
    {
        var sec = result.Sections.Find(s => s.Title == section);
        Assert.NotNull(sec);
        var row = sec!.Rows.Find(r => r.Name == name);
        Assert.NotNull(row);
        return row!;
    }

    [Fact]
    public void Sections_Have_Expected_Titles_In_Order()
    {
        var result = new ReportCompareService().CompareJson(JsonA, JsonB);
        Assert.Equal(new[] { "Оборудование", "Вердикт", "SMART", "Стресс", "Бенчмарки" },
            result.Sections.ConvertAll(s => s.Title));
        Assert.Equal("2026-12-17 10:00:00", result.GeneratedA);
        Assert.Equal("2026-12-17 12:30:00", result.GeneratedB);
        Assert.True(result.HasChanges);
        Assert.True(result.ChangedCount > 0);
        Assert.True(result.RowCount >= result.ChangedCount);
    }

    [Fact]
    public void Different_Reports_Have_Deltas_And_Changed_Flags()
    {
        var result = new ReportCompareService().CompareJson(JsonA, JsonB);

        // Оборудование
        var cpu = Row(result, "Оборудование", "CPU");
        Assert.Equal("Intel Core i5-12400", cpu.A);
        Assert.Equal("AMD Ryzen 5 5600", cpu.B);
        Assert.True(cpu.Changed);
        Assert.Equal("изменилось", cpu.Delta);

        var os = Row(result, "Оборудование", "ОС");
        Assert.Equal("Windows 11 Pro · build 22631", os.A);
        Assert.Equal("Windows 11 Pro · build 26100", os.B);
        Assert.True(os.Changed);

        var ram = Row(result, "Оборудование", "RAM, ГБ");
        Assert.Equal("16", ram.A);
        Assert.Equal("32", ram.B);
        Assert.Equal("+16", ram.Delta);
        Assert.True(ram.Changed);
        Assert.True(ram.NumericDelta);

        var gpu = Row(result, "Оборудование", "GPU");
        Assert.False(gpu.Changed);
        Assert.Equal("нет", gpu.Delta);

        // Вердикт
        var memory = Row(result, "Вердикт", "Память");
        Assert.Equal("Ok", memory.A);
        Assert.Equal("Warning", memory.B);
        Assert.True(memory.Changed);
        Assert.Equal("изменилось", memory.Delta);

        var smartVerdict = Row(result, "Вердикт", "SMART");
        Assert.False(smartVerdict.Changed);
        Assert.Equal("нет", smartVerdict.Delta);

        // SMART
        var temp = Row(result, "SMART", "Samsung 980 — температура, °C");
        Assert.Equal("40", temp.A);
        Assert.Equal("45", temp.B);
        Assert.Equal("+5", temp.Delta);
        Assert.True(temp.Changed);

        var wear = Row(result, "SMART", "Samsung 980 — износ, %");
        Assert.Equal("+1", wear.Delta);
        Assert.True(wear.Changed);

        var health = Row(result, "SMART", "Samsung 980 — здоровье");
        Assert.Equal("OK", health.A);
        Assert.Equal("Warning", health.B);
        Assert.Equal("изменилось", health.Delta);
        Assert.True(health.Changed);

        // Стресс
        var errors = Row(result, "Стресс", "CPU: ошибок");
        Assert.Equal("0", errors.A);
        Assert.Equal("2", errors.B);
        Assert.Equal("+2", errors.Delta);
        Assert.True(errors.Changed);

        var maxTemp = Row(result, "Стресс", "CPU: макс. температура, °C");
        Assert.Equal("70", maxTemp.A);
        Assert.Equal("78", maxTemp.B);
        Assert.Equal("+8", maxTemp.Delta);

        var verdict = Row(result, "Стресс", "CPU: вердикт");
        Assert.Equal("OK", verdict.A);
        Assert.Equal("Ошибки: 2", verdict.B);
        Assert.Equal("изменилось", verdict.Delta);
        Assert.True(verdict.Changed);

        // Бенчмарки
        var bench = Row(result, "Бенчмарки", "CPU (pts)");
        Assert.Equal("1000", bench.A);
        Assert.Equal("1100", bench.B);
        Assert.Equal("+100", bench.Delta);
        Assert.True(bench.Changed);
    }

    [Fact]
    public void Equal_Reports_Have_No_Changes()
    {
        var result = new ReportCompareService().CompareJson(JsonA, JsonA);

        Assert.False(result.HasChanges);
        Assert.Equal(0, result.ChangedCount);
        foreach (var section in result.Sections)
        {
            foreach (var row in section.Rows)
            {
                Assert.False(row.Changed);
                Assert.True(row.Delta == "нет" || row.Delta == "0", $"{row.Name}: Δ={row.Delta}");
            }
        }

        // Числовые строки при равенстве показывают 0, строковые — «нет».
        Assert.Equal("0", Row(result, "Оборудование", "RAM, ГБ").Delta);
        Assert.Equal("0", Row(result, "SMART", "Samsung 980 — температура, °C").Delta);
        Assert.Equal("0", Row(result, "Бенчмарки", "CPU (pts)").Delta);
        Assert.Equal("нет", Row(result, "Оборудование", "CPU").Delta);
        Assert.Equal("нет", Row(result, "Стресс", "CPU: вердикт").Delta);
    }

    [Fact]
    public void Negative_Delta_Is_Signed()
    {
        const string big = """{ "hardware": { "ramTotalGb": 32 }, "benchmarks": [ { "name": "Mem", "score": 500, "unit": "MB/s" } ] }""";
        const string small = """{ "hardware": { "ramTotalGb": 16 }, "benchmarks": [ { "name": "Mem", "score": 450.5, "unit": "MB/s" } ] }""";

        var result = new ReportCompareService().CompareJson(big, small);

        Assert.Equal("-16", Row(result, "Оборудование", "RAM, ГБ").Delta);
        Assert.Equal("-49.5", Row(result, "Бенчмарки", "Mem (MB/s)").Delta);
    }

    [Fact]
    public void Missing_Sections_And_Fields_Show_Dash()
    {
        const string onlyCpu = """{ "hardware": { "cpuName": "Only CPU" } }""";

        var result = new ReportCompareService().CompareJson(onlyCpu, "{}");

        Assert.Equal(5, result.Sections.Count);

        var cpu = Row(result, "Оборудование", "CPU");
        Assert.Equal("Only CPU", cpu.A);
        Assert.Equal("—", cpu.B);
        Assert.True(cpu.Changed);
        Assert.Equal("изменилось", cpu.Delta);

        var gpu = Row(result, "Оборудование", "GPU");
        Assert.Equal("—", gpu.A);
        Assert.Equal("—", gpu.B);
        Assert.Equal("—", gpu.Delta);
        Assert.False(gpu.Changed);

        var ram = Row(result, "Оборудование", "RAM, ГБ");
        Assert.Equal("—", ram.A);
        Assert.Equal("—", ram.B);
        Assert.Equal("—", ram.Delta);
        Assert.False(ram.Changed);

        foreach (var (section, name) in new[]
                 {
                     ("Вердикт", "Вердикт"), ("SMART", "SMART"), ("Стресс", "Стресс"), ("Бенчмарки", "Бенчмарки"),
                 })
        {
            var placeholder = Row(result, section, name);
            Assert.Equal("—", placeholder.A);
            Assert.Equal("—", placeholder.B);
            Assert.Equal("—", placeholder.Delta);
            Assert.False(placeholder.Changed);
        }

        // Два пустых отчёта — отличий нет.
        var empty = new ReportCompareService().CompareJson("{}", "{}");
        Assert.Equal(0, empty.ChangedCount);
        Assert.Equal(5, empty.Sections.Count);
    }

    [Fact]
    public void Missing_Side_In_Array_Section_Shows_Dash_And_Changed()
    {
        const string withDisk = """
        {
          "smart": [ { "model": "Disk A", "health": "OK", "wear": 1, "temperatureC": 35 } ],
          "benchmarks": [ { "name": "Disk", "score": 200, "unit": "MB/s" } ],
          "verdictDetails": [ { "area": "Диски", "status": "Ok", "title": "OK" } ]
        }
        """;
        const string other = """
        {
          "smart": [ { "model": "Disk B", "health": "OK", "wear": 1, "temperatureC": 35 } ],
          "benchmarks": [],
          "verdictDetails": [ { "area": "Диски", "status": "Critical", "title": "Critical" } ]
        }
        """;

        var result = new ReportCompareService().CompareJson(withDisk, other);

        var diskA = Row(result, "SMART", "Disk A — здоровье");
        Assert.Equal("OK", diskA.A);
        Assert.Equal("—", diskA.B);
        Assert.True(diskA.Changed);

        var diskATemp = Row(result, "SMART", "Disk A — температура, °C");
        Assert.Equal("35", diskATemp.A);
        Assert.Equal("—", diskATemp.B);
        Assert.Equal("—", diskATemp.Delta);
        Assert.True(diskATemp.Changed);

        var diskB = Row(result, "SMART", "Disk B — здоровье");
        Assert.Equal("—", diskB.A);
        Assert.Equal("OK", diskB.B);
        Assert.True(diskB.Changed);

        var bench = Row(result, "Бенчмарки", "Disk (MB/s)");
        Assert.Equal("200", bench.A);
        Assert.Equal("—", bench.B);
        Assert.Equal("—", bench.Delta);
        Assert.True(bench.Changed);

        var verdict = Row(result, "Вердикт", "Диски");
        Assert.Equal("Ok", verdict.A);
        Assert.Equal("Critical", verdict.B);
        Assert.Equal("изменилось", verdict.Delta);
    }

    [Fact]
    public void Stress_Uses_Last_Result_Per_Kind()
    {
        const string a = """
        { "stress": [
            { "kind": "Cpu", "errors": 9, "maxTempC": 99, "avgTempC": 90, "stoppedByTemperature": true },
            { "kind": "Cpu", "errors": 0, "maxTempC": 65, "avgTempC": 55, "stoppedByTemperature": false },
            { "kind": "Memory", "errors": 0, "maxTempC": 0, "avgTempC": 0, "stoppedByTemperature": false }
        ] }
        """;
        const string b = """
        { "stress": [
            { "kind": "Cpu", "errors": 0, "maxTempC": 65, "avgTempC": 55, "stoppedByTemperature": false }
        ] }
        """;

        var result = new ReportCompareService().CompareJson(a, b);

        var errors = Row(result, "Стресс", "CPU: ошибок");
        Assert.Equal("0", errors.A); // последний результат, а не первый
        Assert.Equal("0", errors.B);
        Assert.False(errors.Changed);

        var verdict = Row(result, "Стресс", "CPU: вердикт");
        Assert.Equal("OK", verdict.A);
        Assert.Equal("OK", verdict.B);
        Assert.False(verdict.Changed);

        // Память есть только в A: температура 0 в отчёте = нет данных → «—».
        var memTemp = Row(result, "Стресс", "Память: макс. температура, °C");
        Assert.Equal("—", memTemp.A);
        Assert.Equal("—", memTemp.B);
        Assert.False(memTemp.Changed);

        var memVerdict = Row(result, "Стресс", "Память: вердикт");
        Assert.Equal("OK", memVerdict.A);
        Assert.Equal("—", memVerdict.B);
        Assert.True(memVerdict.Changed);
    }

    [Fact]
    public void Compare_Reads_Files_And_Sets_File_Names()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aio-st-cmp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var pathA = Path.Combine(dir, "a.json");
            var pathB = Path.Combine(dir, "b.json");
            File.WriteAllText(pathA, JsonA);
            File.WriteAllText(pathB, JsonB);

            var result = new ReportCompareService().Compare(pathA, pathB);

            Assert.Equal(Path.GetFullPath(pathA), result.FileA);
            Assert.Equal(Path.GetFullPath(pathB), result.FileB);
            Assert.True(result.HasChanges);
            Assert.Equal("+16", Row(result, "Оборудование", "RAM, ГБ").Delta);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Compare_Throws_Clear_Errors_For_Bad_Input()
    {
        var service = new ReportCompareService();

        Assert.Throws<FileNotFoundException>(() => service.Compare("Z:\\no-such-dir\\nope-a.json", "Z:\\no-such-dir\\nope-b.json"));
        Assert.Throws<InvalidDataException>(() => service.CompareJson("{not json", "{}"));
        Assert.Throws<InvalidDataException>(() => service.CompareJson("[]", "{}"));
        Assert.Throws<ArgumentException>(() => service.Compare("", "b.json"));
    }

    [Fact]
    public void Html_Has_Dark_Table_Sections_And_Encoded_Values()
    {
        const string a = """{ "hardware": { "cpuName": "<script>alert(1)</script>" }, "benchmarks": [ { "name": "CPU", "score": 10, "unit": "pts" } ] }""";
        const string b = """{ "hardware": { "cpuName": "Safe CPU" }, "benchmarks": [ { "name": "CPU", "score": 12.5, "unit": "pts" } ] }""";

        var result = new ReportCompareService().CompareJson(a, b);
        result.FileA = "a.json";
        result.FileB = "b.json";

        var html = new ReportCompareService().BuildHtml(result);

        Assert.Contains("<!DOCTYPE html>", html);
        Assert.Contains("#14171c", html);
        Assert.Contains("table class=\"cmp\"", html);
        Assert.Contains("<h2>Оборудование</h2>", html);
        Assert.Contains("<h2>Бенчмарки</h2>", html);
        Assert.Contains("class=\"chg\"", html);
        Assert.Contains("d-chg", html);
        Assert.Contains("+2.5", html);
        Assert.Contains("изменилось", html);
        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public void SaveHtml_Writes_File()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aio-st-cmp-html-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "compare.html");
        try
        {
            var result = new ReportCompareService().CompareJson(JsonA, JsonB);
            new ReportCompareService().SaveHtml(result, path);

            Assert.True(File.Exists(path));
            var html = File.ReadAllText(path);
            Assert.Contains("<h2>SMART</h2>", html);
            Assert.Contains("Samsung 980 — температура, &#176;C", html);
            Assert.Contains("изменилось", html);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Roundtrip_With_AiReportBuilder_Json()
    {
        var builder = new AiReportBuilder();
        var jsonA = builder.BuildJson(BuildData("Intel Core i5-12400", 16, 40, 0, 1000, "Ok"));
        var jsonB = builder.BuildJson(BuildData("AMD Ryzen 5 5600", 32, 46, 2, 1150, "Warning"));

        var result = new ReportCompareService().CompareJson(jsonA, jsonB);

        Assert.Equal(5, result.Sections.Count);
        Assert.True(result.HasChanges);

        Assert.True(Row(result, "Оборудование", "CPU").Changed);
        Assert.Equal("+16", Row(result, "Оборудование", "RAM, ГБ").Delta);
        Assert.Equal("+6", Row(result, "SMART", "TestDisk 1TB — температура, °C").Delta);
        Assert.Equal("+2", Row(result, "Стресс", "CPU: ошибок").Delta);
        Assert.Equal("+150", Row(result, "Бенчмарки", "CPU (pts)").Delta);
        Assert.Equal("Ok", Row(result, "Вердикт", "SMART").A);
        Assert.Equal("Warning", Row(result, "Вердикт", "SMART").B);

        var same = new ReportCompareService().CompareJson(jsonA, jsonA);
        Assert.False(same.HasChanges);
    }

    [Fact]
    public void Real_Report_Files_Compare_Without_Errors()
    {
        var files = FindRealReportJson();
        if (files.Count == 0) return; // реальных JSON-отчётов рядом нет — тест не падает

        var service = new ReportCompareService();

        var self = service.Compare(files[0], files[0]);
        Assert.Equal(5, self.Sections.Count);
        Assert.False(self.HasChanges);
        Assert.True(self.RowCount > 0);

        if (files.Count > 1)
        {
            var pair = service.Compare(files[0], files[1]);
            Assert.Equal(5, pair.Sections.Count);
            Assert.True(pair.RowCount > 0);
            Assert.True(pair.ChangedCount <= pair.RowCount);
        }
    }

    // ------------------------------------------------------------------ helpers

    private static ReportData BuildData(string cpu, double ramGb, int tempC, int stressErrors, double benchScore, string verdictStatus)
    {
        return new ReportData
        {
            Generated = new DateTime(2026, 12, 17, 10, 0, 0),
            Hardware = new HardwareInfo
            {
                HostName = "TEST-HOST",
                CpuName = cpu,
                CpuCores = 8,
                CpuThreads = 16,
                RamTotalGb = ramGb,
                RamModules = "2 x 16 GB",
                Disks = "TestDisk 1TB",
                Gpus = "Test GPU",
                OsCaption = "Windows 11 Pro",
                OsBuild = "26100",
            },
            Smart = new List<SmartInfo>
            {
                new()
                {
                    Model = "TestDisk 1TB",
                    MediaType = "SSD",
                    SizeGb = 932,
                    Health = tempC > 42 ? "Warning" : "OK",
                    PowerOnHours = 1234,
                    Wear = 5,
                    TemperatureC = tempC,
                },
            },
            Events = new EventSummary(),
            Stress = new List<object>
            {
                new StressResult
                {
                    Kind = StressKind.Cpu,
                    Duration = TimeSpan.FromSeconds(60),
                    Errors = stressErrors,
                    MinTempC = 40,
                    MaxTempC = 70 + stressErrors,
                    AvgTempC = 60,
                    AvgCpuLoadPct = 99,
                    AvgCpuClockMhz = 4000,
                    Summary = "CPU stress",
                },
            },
            Benchmarks = new List<object>
            {
                new BenchmarkResult { Name = "CPU", Score = benchScore, Unit = "pts", Details = "" },
            },
            VerdictDetails = new List<VerdictLine>
            {
                new() { Area = "SMART", Status = verdictStatus, Title = verdictStatus, Detail = "" },
            },
        };
    }

    private static List<string> FindRealReportJson()
    {
        var found = new List<string>();
        var roots = new List<string>();

        try
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "AIO-ST.sln")))
                {
                    roots.Add(Path.Combine(dir.FullName, "log"));
                    break;
                }
            }
        }
        catch { }

        try
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(docs)) roots.Add(Path.Combine(docs, "AIO-ST"));
        }
        catch { }

        foreach (var root in roots)
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                foreach (var path in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
                {
                    if (path.IndexOf("benchmarks", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string head;
                    try
                    {
                        using var reader = new StreamReader(path);
                        var buffer = new char[2048];
                        int n = reader.Read(buffer, 0, buffer.Length);
                        head = new string(buffer, 0, n);
                    }
                    catch { continue; }

                    if (head.IndexOf("\"hardware\"", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        head.IndexOf("\"verdictDetails\"", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        found.Add(path);
                        if (found.Count >= 4) return found;
                    }
                }
            }
            catch { }
        }

        return found;
    }
}
