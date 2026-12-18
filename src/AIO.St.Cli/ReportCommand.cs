using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;

namespace AIO.St.Cli;

/// <summary>Команда report: сбор ReportData и сохранение отчёта (HTML, PDF, AI Markdown или JSON).</summary>
internal static class ReportCommand
{
    private const int EventsDays = 7;

    public static int Run(string[] args, int start)
    {
        var map = ArgMap.Parse(args, start);
        map.RejectUnknown("out", "stress", "format", "ai", "compare", "certificate", "cert");

        // Режим сравнения двух JSON-отчётов: report --compare A.json B.json [--out compare.html]
        if (map.Has("compare"))
        {
            return RunCompare(map);
        }

        // Сертификат стабильности: report --certificate [--stress cpu:60] --out cert.pdf
        // (--cert — короткий алиас).
        bool certificate = false;
        foreach (var flag in new[] { "certificate", "cert" })
        {
            if (map.Has(flag))
            {
                map.ExpectFlag(flag);
                certificate = true;
            }
        }

        var outPath = map.GetString("out");
        if (!map.Has("out"))
        {
            map.Errors.Add("не указан обязательный параметр '--out <path>'");
        }

        // Формат отчёта: --format md|html|json|pdf, --ai = алиас --format md,
        // иначе формат определяется по расширению --out.
        string format = "";
        if (map.Has("ai"))
        {
            map.ExpectFlag("ai");
        }

        if (map.Has("format"))
        {
            var rawFormat = map.GetString("format");
            if (rawFormat != null)
            {
                switch (rawFormat.Trim().ToLowerInvariant())
                {
                    case "md":
                    case "markdown":
                        format = "md";
                        break;
                    case "html":
                        format = "html";
                        break;
                    case "json":
                        format = "json";
                        break;
                    case "pdf":
                        format = "pdf";
                        break;
                    default:
                        map.Errors.Add($"параметр '--format': неизвестный формат '{rawFormat}' (допустимо: md | html | json | pdf)");
                        break;
                }
            }
        }

        if (map.Has("ai"))
        {
            if (format.Length == 0)
            {
                format = "md";
            }
            else if (format != "md")
            {
                map.Errors.Add($"параметр '--ai' несовместим с '--format {format}' (используйте --format md)");
            }
        }

        if (format.Length == 0)
        {
            format = InferFormat(outPath);
        }

        if (certificate)
        {
            if (map.Has("ai"))
            {
                map.Errors.Add("параметр '--ai' несовместим с '--certificate'");
            }
            if (map.Has("format") && format != "pdf")
            {
                map.Errors.Add($"параметр '--format {format}' несовместим с '--certificate' (сертификат всегда PDF)");
            }
            format = "pdf";
        }

        StressKind? stressKind = null;
        double stressSeconds = 60;
        if (map.Has("stress"))
        {
            var spec = map.GetString("stress");
            if (spec != null)
            {
                string kindPart = spec;
                string? secondsPart = null;
                var colon = spec.IndexOf(':');
                if (colon >= 0)
                {
                    kindPart = spec.Substring(0, colon);
                    secondsPart = spec.Substring(colon + 1);
                }

                if (!StressCommand.TryParseKind(kindPart, out var parsedKind))
                {
                    map.Errors.Add($"параметр '--stress': неизвестный вид '{kindPart}' (формат kind[:seconds], например cpu:60)");
                }
                else
                {
                    stressKind = parsedKind;
                }

                if (secondsPart != null)
                {
                    if (!double.TryParse(secondsPart, NumberStyles.Float, CultureInfo.InvariantCulture, out stressSeconds) ||
                        double.IsNaN(stressSeconds) || double.IsInfinity(stressSeconds) || stressSeconds < 0.5 || stressSeconds > 86400)
                    {
                        map.Errors.Add($"параметр '--stress': некорректная длительность '{secondsPart}' (секунды, 0.5..86400)");
                    }
                }
            }
        }

        if (map.Positional.Count > 0)
        {
            map.Errors.Add($"лишний аргумент '{map.Positional[0]}'");
        }

        if (map.Errors.Count > 0 || string.IsNullOrWhiteSpace(outPath))
        {
            return Cli.UsageError(map);
        }

        var data = new ReportData
        {
            Generated = DateTime.Now,
            Hardware = new HardwareInfo(),
            Smart = new List<SmartInfo>(),
            Events = new EventSummary(),
            Stress = new List<object>(),
            Benchmarks = new List<object>(),
            Verdict = new List<string>(),
        };

        // 1. Железо (WMI). Если недоступно — отчёт всё равно формируем.
        try
        {
            IHardwareCollector collector = new HardwareCollector();
            var hw = collector.Collect();
            if (hw != null)
            {
                data.Hardware = hw;
            }
        }
        catch (Exception ex)
        {
            Warn("железо: " + ex.Message);
        }

        // 2. SMART.
        try
        {
            ISmartService smart = new SmartService();
            data.Smart = smart.Collect() ?? new List<SmartInfo>();
        }
        catch (Exception ex)
        {
            Warn("SMART: " + ex.Message);
        }

        // 3. События журналов.
        try
        {
            IEventLogService events = new EventLogService();
            var summary = events.Collect(EventsDays);
            if (summary != null)
            {
                data.Events = summary;
                summary.TopProviders ??= new List<string>();
                summary.Items ??= new List<EventItem>();
            }
        }
        catch (Exception ex)
        {
            Warn("события: " + ex.Message);
        }

        // 4. Стресс-тест (если запрошен).
        if (stressKind.HasValue)
        {
            RunStress(data, stressKind.Value, stressSeconds);
        }

        // 5. Вердикт.
        data.Verdict = BuildVerdict(data);
        FillVerdictDetails(data);

        // 6. Сохранение отчёта в выбранном формате.
        var fullPath = SafeFullPath(outPath!);
        try
        {
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir!);
            }
        }
        catch (Exception ex)
        {
            return Cli.Fail(Cli.RuntimeError, "не удалось создать каталог для отчёта: " + ex.Message);
        }

        if (certificate)
        {
            CertificateService.SaveCertificate(data, fullPath);
        }
        else if (format == "html")
        {
            IReportService report = new ReportService();
            report.SaveHtml(data, fullPath);
        }
        else if (format == "pdf")
        {
            ReportPdfService.SavePdf(data, fullPath);
        }
        else
        {
            IAiReportBuilder ai = new AiReportBuilder();
            ai.Save(data, fullPath, json: format == "json");
        }

        string sizeText = "";
        try
        {
            var info = new FileInfo(fullPath);
            if (info.Exists)
            {
                sizeText = string.Create(CultureInfo.InvariantCulture, $" ({info.Length} байт)");
            }
        }
        catch
        {
            // Размер файла — необязательная информация.
        }

        Console.WriteLine((certificate ? "Сертификат сохранён: " : "Отчёт сохранён: ") + fullPath + sizeText);
        return Cli.Ok;
    }

    private static void FillVerdictDetails(ReportData data)
    {
        try
        {
            var stress = data.Stress.OfType<StressResult>().ToList();
            var bench = data.Benchmarks.OfType<BenchmarkResult>().ToList();

            ISensorService? sensors = null;
            try
            {
                sensors = new SensorService();
                sensors.Update();
                data.Sensors = sensors.GetAll()?.ToList() ?? new List<SensorItem>();
            }
            catch { /* no rights — verdict will say "Нет данных" for sensors */ }

            try
            {
                var items = new VerdictService().Evaluate(
                    data.Hardware ?? new HardwareInfo(),
                    data.Smart ?? new List<SmartInfo>(),
                    data.Events ?? new EventSummary(),
                    stress,
                    bench,
                    data.Sensors);
                data.VerdictDetails = items.Select(i => new VerdictLine
                {
                    Area = i.Area,
                    Status = i.Status.ToString(),
                    Title = i.Title,
                    Detail = i.Detail
                }).ToList();
            }
            catch { }

            try { sensors?.Dispose(); } catch { }
        }
        catch { }
    }

    private static void RunStress(ReportData data, StressKind kind, double seconds)
    {
        var config = new StressConfig
        {
            Kind = kind,
            Duration = TimeSpan.FromSeconds(seconds),
        };

        ISensorService? sensors = null;
        try
        {
            try
            {
                sensors = new SensorService();
                sensors.Open();
            }
            catch (Exception ex)
            {
                Warn("датчики: " + ex.Message);
                SafeDispose(sensors);
                sensors = null;
            }

            Console.WriteLine("Стресс-тест для отчёта: " + kind + ", " + seconds.ToString("0.###", CultureInfo.InvariantCulture) + " с...");
            var runner = new StressTestRunner(sensors!);
            var result = runner.RunAsync(config, new SilentProgress(), CancellationToken.None).GetAwaiter().GetResult();
            if (result != null)
            {
                data.Stress.Add(result);
                Console.WriteLine("  " + Output.Text(result.Summary) + " (ошибок: " + result.Errors.ToString(CultureInfo.InvariantCulture) + ")");
            }
        }
        catch (Exception ex)
        {
            Warn("стресс-тест: " + ex.Message);
        }
        finally
        {
            SafeDispose(sensors);
        }
    }

    private static void SafeDispose(ISensorService? sensors)
    {
        if (sensors == null)
        {
            return;
        }

        try
        {
            sensors.Dispose();
        }
        catch
        {
            // Игнорируем ошибки освобождения датчиков.
        }
    }

    private static List<string> BuildVerdict(ReportData data)
    {
        var verdict = new List<string>();
        var hw = data.Hardware ?? new HardwareInfo();

        if (!string.IsNullOrWhiteSpace(hw.CpuName))
        {
            verdict.Add($"CPU: {hw.CpuName} — {hw.CpuCores} ядер / {hw.CpuThreads} потоков");
        }

        if (hw.RamTotalGb > 0)
        {
            verdict.Add($"ОЗУ: {Output.Num(hw.RamTotalGb, "0.#")} GB");
        }

        if (data.Smart != null)
        {
            foreach (var disk in data.Smart)
            {
                if (disk == null)
                {
                    continue;
                }

                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(disk.Health))
                {
                    parts.Add(disk.Health!);
                }

                parts.Add($"износ {disk.Wear}%");
                parts.Add($"{disk.PowerOnHours} ч");
                if (disk.TemperatureC > 0)
                {
                    parts.Add($"{disk.TemperatureC}°C");
                }

                if (disk.ReadErrors > 0 || disk.WriteErrors > 0)
                {
                    parts.Add($"ошибки чтения/записи: {disk.ReadErrors}/{disk.WriteErrors}");
                }

                verdict.Add($"Диск: {Output.Text(disk.Model)} — " + string.Join(", ", parts));
            }
        }

        var ev = data.Events ?? new EventSummary();
        if (ev.TotalErrors > 0 || ev.TotalWarnings > 0)
        {
            verdict.Add($"События за {EventsDays} дн.: {ev.TotalErrors} ошибок, {ev.TotalWarnings} предупреждений");
        }
        else
        {
            verdict.Add($"События за {EventsDays} дн.: ошибок и предупреждений нет");
        }

        if (data.Stress != null)
        {
            foreach (var item in data.Stress)
            {
                if (item is StressResult sr)
                {
                    var text = $"Стресс {sr.Kind}: ошибок {sr.Errors}, макс. температура {Output.Num(sr.MaxTempC, "0.#")}°C";
                    if (sr.StoppedByTemperature)
                    {
                        text += " (остановлен по температуре)";
                    }

                    verdict.Add(text);
                }
            }
        }

        return verdict;
    }

    private static int RunCompare(ArgMap map)
    {
        foreach (var incompatible in new[] { "stress", "format", "ai", "certificate", "cert" })
        {
            if (map.Has(incompatible))
            {
                map.Errors.Add($"параметр '--{incompatible}' несовместим с '--compare'");
            }
        }

        var fileA = map.GetString("compare");
        string? fileB = map.Positional.Count > 0 ? map.Positional[0] : null;
        if (fileB == null)
        {
            map.Errors.Add("не указан второй файл: report --compare <A.json> <B.json> [--out <compare.html>]");
        }
        if (map.Positional.Count > 1)
        {
            map.Errors.Add($"лишний аргумент '{map.Positional[1]}'");
        }

        string? outPath = null;
        if (map.Has("out"))
        {
            outPath = map.GetString("out");
        }

        if (map.Errors.Count > 0 || string.IsNullOrWhiteSpace(fileA) || string.IsNullOrWhiteSpace(fileB))
        {
            return Cli.UsageError(map);
        }

        CompareResult result;
        try
        {
            result = new ReportCompareService().Compare(fileA!, fileB!);
        }
        catch (Exception ex)
        {
            return Cli.Fail(Cli.RuntimeError, "не удалось сравнить отчёты: " + ex.Message);
        }

        PrintCompare(result);

        if (!string.IsNullOrWhiteSpace(outPath))
        {
            var fullPath = SafeFullPath(outPath!);
            try
            {
                new ReportCompareService().SaveHtml(result, fullPath);
            }
            catch (Exception ex)
            {
                return Cli.Fail(Cli.RuntimeError, "не удалось сохранить HTML-сравнение: " + ex.Message);
            }

            string sizeText = "";
            try
            {
                var info = new FileInfo(fullPath);
                if (info.Exists)
                {
                    sizeText = string.Create(CultureInfo.InvariantCulture, $" ({info.Length} байт)");
                }
            }
            catch
            {
                // Размер файла — необязательная информация.
            }

            Console.WriteLine("Сравнение сохранено: " + fullPath + sizeText);
        }

        return Cli.Ok;
    }

    private static void PrintCompare(CompareResult result)
    {
        Console.WriteLine("Сравнение отчётов");
        Console.WriteLine("  A: " + FileLine(result.FileA, result.GeneratedA));
        Console.WriteLine("  B: " + FileLine(result.FileB, result.GeneratedB));

        foreach (var section in result.Sections)
        {
            Console.WriteLine();
            Console.WriteLine("== " + section.Title + " ==");
            var rows = new List<string[]>();
            foreach (var row in section.Rows)
            {
                rows.Add(new[] { row.Name, row.A, row.B, row.Delta });
            }
            Output.Table(new[] { "Название", "A", "B", "Δ" }, rows);
        }

        Console.WriteLine();
        Console.WriteLine("Отличий: " + result.ChangedCount.ToString(CultureInfo.InvariantCulture) +
                          " из " + result.RowCount.ToString(CultureInfo.InvariantCulture));
    }

    private static string FileLine(string path, string generated)
    {
        string p = string.IsNullOrWhiteSpace(path) ? "—" : path.Trim();
        if (string.IsNullOrWhiteSpace(generated)) return p;
        return p + "  (сформирован: " + generated + ")";
    }

    private static string InferFormat(string? path)
    {
        string ext = "";
        try
        {
            ext = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
        }
        catch
        {
            ext = "";
        }

        switch (ext)
        {
            case ".md":
            case ".markdown":
                return "md";
            case ".json":
                return "json";
            case ".pdf":
                return "pdf";
            default:
                return "html";
        }
    }

    private static string SafeFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    private static void Warn(string message)
    {
        Console.Error.WriteLine("WARN: " + message);
    }

    private sealed class SilentProgress : IProgress<StressSample>
    {
        public void Report(StressSample value)
        {
            // Для отчёта промежуточный прогресс не печатаем.
        }
    }
}
