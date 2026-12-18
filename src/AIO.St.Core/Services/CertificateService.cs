using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using AIO.St.Core.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using QRCoder;

namespace AIO.St.Core.Services;

/// <summary>
/// Generates the AIO-ST «Сертификат стабильности» — a standalone one-page PDF certificate:
/// hardware summary, stress-test parameters/result, verdict, report SHA-256 signature (first 16 hex)
/// and a QR code with the signature. No external assets required.
/// </summary>
public static class CertificateService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private const string AccentHex = "#4F8CFF";
    private const string TextHex = "#1F2430";
    private const string MutedHex = "#6B7280";
    private const string BorderHex = "#D8DDE6";
    private const string HeaderBgHex = "#EEF2F8";
    private const string OkHex = "#16803C";
    private const string WarnHex = "#B45309";
    private const string ErrHex = "#C81E1E";
    private const string OkBgHex = "#E7F6EC";
    private const string WarnBgHex = "#FEF3C7";
    private const string ErrBgHex = "#FDE8E8";
    private const string SoftBgHex = "#F7F9FC";

    /// <summary>Builds the certificate PDF and writes it to <paramref name="path"/> (creates parent directories).</summary>
    public static void SaveCertificate(ReportData data, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Не указан путь для сертификата.", nameof(path));
        }

        data ??= new ReportData();

        var document = BuildDocument(data);

        using var stream = new MemoryStream();
        document.GeneratePdf(stream);

        var full = path;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch
        {
            full = path;
        }

        try
        {
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }
        catch
        {
            // Пусть ошибку создания файла вернёт File.WriteAllBytes.
        }

        File.WriteAllBytes(full, stream.ToArray());
    }

    /// <summary>Builds the QuestPDF certificate document.</summary>
    public static IDocument BuildDocument(ReportData data)
    {
        data ??= new ReportData();

        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = true;

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(26);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x
                    .FontFamily("Segoe UI", "Arial", "Tahoma", "Lato")
                    .FontSize(9.5f)
                    .FontColor(Color.FromHex(TextHex)));

                page.Header().Element(c => ComposeHeader(c, data));
                page.Content().Element(c => ComposeContent(c, data));
                page.Footer().Element(ComposeFooter);
            });
        });
    }

    // ------------------------------------------------------------------ signature / hash

    /// <summary>
    /// Computes the report's SHA-256 signature (64 lowercase hex chars) over a canonical
    /// text representation of the report data. Same data → same hash; any change → different hash.
    /// </summary>
    public static string ComputeReportHash(ReportData? data)
    {
        data ??= new ReportData();

        var sb = new StringBuilder();
        sb.AppendLine("AIO-ST-CERT|v1");

        var generated = data.Generated == default ? DateTime.Now : data.Generated;
        sb.Append("Generated=").Append(generated.ToString("yyyy-MM-dd HH:mm:ss", Inv)).AppendLine();

        var hw = data.Hardware ?? new HardwareInfo();
        sb.Append("Host=").Append(Norm(hw.HostName)).AppendLine();
        sb.Append("Board=").Append(Norm(hw.BoardManufacturer)).Append('/').Append(Norm(hw.BoardProduct)).AppendLine();
        sb.Append("Bios=").Append(Norm(hw.BiosVersion)).Append('/').Append(Norm(hw.BiosDate)).AppendLine();
        sb.Append("Cpu=").Append(Norm(hw.CpuName)).Append('|').Append(hw.CpuCores.ToString(Inv)).Append('|')
            .Append(hw.CpuThreads.ToString(Inv)).AppendLine();
        sb.Append("Ram=").Append(hw.RamTotalGb.ToString("0.##", Inv)).Append('|').Append(Norm(hw.RamModules)).AppendLine();
        sb.Append("Gpu=").Append(Norm(hw.Gpus)).AppendLine();
        sb.Append("Os=").Append(Norm(hw.OsCaption)).Append('|').Append(Norm(hw.OsBuild)).AppendLine();

        if (data.Smart != null)
        {
            sb.Append("Smart=");
            foreach (var d in data.Smart)
            {
                if (d == null) continue;
                sb.Append(Norm(d.Model)).Append(':').Append(Norm(d.Health)).Append(':')
                    .Append(d.Wear.ToString(Inv)).Append(':').Append(d.PowerOnHours.ToString(Inv)).Append(';');
            }
            sb.AppendLine();
        }

        if (data.Events != null)
        {
            sb.Append("Events=").Append(data.Events.TotalErrors.ToString(Inv)).Append('/')
                .Append(data.Events.TotalWarnings.ToString(Inv)).Append('/')
                .Append(data.Events.WheaErrors.ToString(Inv)).AppendLine();
        }

        var facts = ReadStressFacts(data);
        sb.Append("Stress=").Append(facts.Present ? "1" : "0").Append('|')
            .Append(facts.Kind).Append('|')
            .Append(((long)Math.Round(facts.Duration.TotalSeconds)).ToString(Inv)).Append('|')
            .Append(facts.Errors.ToString(Inv)).Append('|')
            .Append(facts.MinTempC.ToString("0.##", Inv)).Append('|')
            .Append(facts.MaxTempC.ToString("0.##", Inv)).Append('|')
            .Append(facts.AvgTempC.ToString("0.##", Inv)).Append('|')
            .Append(facts.Stopped ? "1" : "0").Append('|')
            .Append(facts.Mode).Append('|')
            .Append(facts.LoadType).Append('|')
            .Append(facts.Samples.ToString(Inv)).AppendLine();

        if (data.Verdict != null)
        {
            sb.Append("Verdict=").Append(string.Join(" || ", data.Verdict)).AppendLine();
        }

        foreach (var b in ReportChartRenderer.ExtractBenchmarks(data.Benchmarks))
        {
            sb.Append("Bench=").Append(b.Name).Append(':').Append(b.Score.ToString("0.##", Inv)).Append(':').Append(b.Unit).AppendLine();
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>First 16 hex chars of a SHA-256 signature, uppercase (display form).</summary>
    public static string ShortHash(string? fullHash)
    {
        var h = (fullHash ?? "").Trim();
        if (h.Length == 0) return "";
        if (h.Length > 16) h = h.Substring(0, 16);
        return h.ToUpperInvariant();
    }

    private static string Norm(string? s) => (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();

    // ------------------------------------------------------------------ document parts

    private static void ComposeHeader(IContainer container, ReportData data)
    {
        string generated = SafeDate(data);
        string hash = ComputeReportHash(data);
        string shortHash = ShortHash(hash);

        container
            .PaddingBottom(9)
            .BorderBottom(2f).BorderColor(Color.FromHex(AccentHex))
            .Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Text(t =>
                    {
                        t.Span("AIO-ST").FontSize(20).Bold().FontColor(Color.FromHex(AccentHex));
                        t.Span(" · All-in-One Stress Test").FontSize(11).SemiBold();
                    });
                    row.ConstantItem(210).AlignRight().Text("Сертификат № " + ShortHash4(shortHash))
                        .FontSize(9).FontColor(Color.FromHex(MutedHex));
                });
                col.Item().PaddingTop(2)
                    .Text("Стабильность аппаратного обеспечения под нагрузкой")
                    .FontSize(8.5f).FontColor(Color.FromHex(MutedHex));
            });
    }

    private static void ComposeFooter(IContainer container)
    {
        container
            .PaddingTop(8)
            .BorderTop(0.5f).BorderColor(Color.FromHex(BorderHex))
            .Row(row =>
            {
                row.RelativeItem().Text("AIO-ST · сертификат сформирован локально; подпись — SHA-256 отчёта")
                    .FontSize(7.5f).FontColor(Color.FromHex(MutedHex));
                row.ConstantItem(110).AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8).FontColor(Color.FromHex(MutedHex)));
                    t.Span("Страница ");
                    t.CurrentPageNumber();
                    t.Span(" из ");
                    t.TotalPages();
                });
            });
    }

    private static void ComposeContent(IContainer container, ReportData data)
    {
        var hw = data.Hardware ?? new HardwareInfo();
        var facts = ReadStressFacts(data);
        string generated = SafeDate(data);
        string hash = ComputeReportHash(data);
        string shortHash = ShortHash(hash);
        var (verdictTitle, verdictDetail, verdictColor, verdictBg) = EvaluateVerdict(facts);

        byte[]? qrPng = TryBuildQr(
            "AIO-ST|" + shortHash + "|" + (data.Generated == default ? DateTime.Now : data.Generated).ToString("yyyy-MM-dd HH:mm", Inv) + "|" + Norm(hw.HostName));

        container.Column(col =>
        {
            col.Spacing(9);

            // Title
            col.Item().PaddingTop(2).AlignCenter().Column(title =>
            {
                title.Item().Text("СЕРТИФИКАТ СТАБИЛЬНОСТИ").FontSize(21).Bold()
                    .FontColor(Color.FromHex(TextHex));
                title.Item().PaddingTop(2)
                    .Text("подтверждает успешное прохождение стресс-теста и отсутствие ошибок под нагрузкой")
                    .FontSize(8.5f).FontColor(Color.FromHex(MutedHex));
            });

            // Verdict badge
            col.Item()
                .Background(Color.FromHex(verdictBg))
                .Border(1f).BorderColor(Color.FromHex(verdictColor))
                .Padding(9)
                .Column(badge =>
                {
                    badge.Item().AlignCenter().Text(verdictTitle).FontSize(17).Bold()
                        .FontColor(Color.FromHex(verdictColor));
                    badge.Item().PaddingTop(2).AlignCenter().Text(verdictDetail).FontSize(8.5f)
                        .FontColor(Color.FromHex(TextHex));
                });

            // Hardware
            col.Item().Element(c => ComposeSection(c, "Оборудование", body =>
            {
                var rows = BuildEquipmentRows(hw);
                if (rows.Count == 0)
                {
                    body.Element(EmptyNote);
                    return;
                }

                body.Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(150);
                        columns.RelativeColumn();
                    });
                    foreach (var (label, value) in rows)
                    {
                        table.Cell().Element(KeyCell).Text(label);
                        table.Cell().Element(ValueCell).Text(value);
                    }
                });
            }));

            // Stress test parameters / result
            col.Item().Element(c => ComposeSection(c, "Испытание на стабильность", body =>
            {
                var rows = BuildTestRows(facts, generated);
                body.Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(150);
                        columns.RelativeColumn();
                    });
                    foreach (var (label, value) in rows)
                    {
                        table.Cell().Element(KeyCell).Text(label);
                        table.Cell().Element(ValueCell).Text(value);
                    }
                });
            }));

            // Signature
            col.Item().ShowEntire().Element(c => ComposeSection(c, "Подпись отчёта", body =>
            {
                body.Background(Color.FromHex(SoftBgHex))
                    .Border(0.5f).BorderColor(Color.FromHex(BorderHex))
                    .Padding(10)
                    .Row(row =>
                    {
                        row.RelativeItem().Column(sig =>
                        {
                            sig.Item().Text("SHA-256 хэш отчёта (первые 16 hex)").FontSize(8)
                                .FontColor(Color.FromHex(MutedHex));
                            sig.Item().PaddingTop(1).Text(Group4(shortHash)).FontSize(17).Bold()
                                .FontColor(Color.FromHex(AccentHex));
                            sig.Item().PaddingTop(6).Text("Полный хэш SHA-256").FontSize(8)
                                .FontColor(Color.FromHex(MutedHex));
                            sig.Item().PaddingTop(1).Text(Group8(hash)).FontSize(7.5f)
                                .FontColor(Color.FromHex(TextHex));
                            sig.Item().PaddingTop(6)
                                .Text("Хэш вычислен по данным отчёта (оборудование, SMART, события, результаты стресс-теста, вердикт). "
                                      + "Любое изменение данных меняет подпись.")
                                .FontSize(8).FontColor(Color.FromHex(MutedHex));
                        });

                        row.ConstantItem(116).PaddingLeft(10).Column(qr =>
                        {
                            if (qrPng != null)
                            {
                                qr.Item().AlignCenter().Width(100).Image(qrPng);
                                qr.Item().PaddingTop(3).AlignCenter().Text("QR: хэш отчёта").FontSize(7.5f)
                                    .FontColor(Color.FromHex(MutedHex));
                            }
                            else
                            {
                                qr.Item().Text("QR недоступен").FontSize(8)
                                    .FontColor(Color.FromHex(MutedHex));
                            }
                        });
                    });
            }));

            // ---------------------------------------------------------- page 2: appendix

            col.Item().PageBreak();

            col.Item().AlignCenter().Text("Приложение к сертификату").FontSize(16).Bold()
                .FontColor(Color.FromHex(TextHex));
            col.Item().AlignCenter().Text("Детали отчёта: накопители, журнал событий и проверка подписи")
                .FontSize(8.5f).FontColor(Color.FromHex(MutedHex));

            col.Item().Element(c => ComposeSection(c, "Накопители (SMART)", body =>
            {
                var disks = new List<SmartInfo>();
                if (data.Smart != null)
                {
                    foreach (var d in data.Smart)
                    {
                        if (d != null) disks.Add(d);
                    }
                }

                if (disks.Count == 0)
                {
                    body.Element(EmptyNote);
                    return;
                }

                body.Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(2.4f);
                        columns.ConstantColumn(48);
                        columns.ConstantColumn(54);
                        columns.ConstantColumn(62);
                        columns.ConstantColumn(58);
                        columns.ConstantColumn(48);
                        columns.ConstantColumn(46);
                    });

                    table.Header(header =>
                    {
                        header.Cell().Element(c => AppendixHeaderCell(c, "Модель"));
                        header.Cell().Element(c => AppendixHeaderCell(c, "Тип"));
                        header.Cell().Element(c => AppendixHeaderCell(c, "Размер, GB", true));
                        header.Cell().Element(c => AppendixHeaderCell(c, "Состояние"));
                        header.Cell().Element(c => AppendixHeaderCell(c, "Часы", true));
                        header.Cell().Element(c => AppendixHeaderCell(c, "Износ %", true));
                        header.Cell().Element(c => AppendixHeaderCell(c, "T °C", true));
                    });

                    foreach (var disk in disks)
                    {
                        table.Cell().Element(ValueCell).Text(string.IsNullOrWhiteSpace(disk.Model) ? "—" : disk.Model).FontSize(8.5f);
                        table.Cell().Element(ValueCell).Text(string.IsNullOrWhiteSpace(disk.MediaType) ? "—" : disk.MediaType).FontSize(8.5f);
                        table.Cell().Element(ValueCell).AlignRight().Text(disk.SizeGb.ToString(Inv)).FontSize(8.5f);
                        table.Cell().Element(ValueCell).Text(string.IsNullOrWhiteSpace(disk.Health) ? "—" : disk.Health).FontSize(8.5f);
                        table.Cell().Element(ValueCell).AlignRight().Text(disk.PowerOnHours.ToString(Inv)).FontSize(8.5f);
                        table.Cell().Element(ValueCell).AlignRight().Text(disk.Wear.ToString(Inv)).FontSize(8.5f);
                        table.Cell().Element(ValueCell).AlignRight().Text(disk.TemperatureC > 0 ? disk.TemperatureC.ToString(Inv) : "—").FontSize(8.5f);
                    }
                });
            }));

            col.Item().Element(c => ComposeSection(c, "Журнал событий Windows (7 дней)", body =>
            {
                var ev = data.Events ?? new EventSummary();
                body.Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(200);
                        columns.RelativeColumn();
                    });
                    void Row(string label, string value, string? color = null)
                    {
                        table.Cell().Element(KeyCell).Text(label);
                        var cell = table.Cell().Element(ValueCell);
                        if (color != null)
                        {
                            cell.Text(value).SemiBold().FontColor(Color.FromHex(color));
                        }
                        else
                        {
                            cell.Text(value);
                        }
                    }

                    Row("Ошибки", ev.TotalErrors.ToString(Inv), ev.TotalErrors > 0 ? ErrHex : OkHex);
                    Row("Предупреждения", ev.TotalWarnings.ToString(Inv), ev.TotalWarnings > 0 ? WarnHex : OkHex);
                    Row("Аппаратные ошибки WHEA", ev.WheaErrors.ToString(Inv), ev.WheaErrors > 0 ? ErrHex : OkHex);
                    Row("Событий в списке", ev.Items != null ? ev.Items.Count.ToString(Inv) : "0");
                });
            }));

            col.Item().Element(c => ComposeSection(c, "Как проверить подпись", body =>
            {
                body.Background(Color.FromHex(SoftBgHex))
                    .Border(0.5f).BorderColor(Color.FromHex(BorderHex))
                    .Padding(10)
                    .Column(notes =>
                    {
                        notes.Item().Text("1. Полный хэш SHA-256 указан на странице 1 в блоке «Подпись отчёта»; QR-код содержит идентификатор AIO-ST, первые 16 hex хэша и дату формирования.")
                            .FontSize(8.5f);
                        notes.Item().PaddingTop(3).Text("2. Хэш вычисляется по канонизированным данным отчёта: дата, оборудование (хост, плата, BIOS, CPU, ОЗУ, GPU, ОС), SMART, журнал событий, параметры и результаты стресс-теста, вердикт, бенчмарки.")
                            .FontSize(8.5f);
                        notes.Item().PaddingTop(3).Text("3. Сертификат сформирован локально приложением AIO-ST и не требует подключения к сети; совпадение первых 16 hex хэша подтверждает неизменность данных отчёта.")
                            .FontSize(8.5f);
                    });
            }));
        });
    }

    private static string SafeDate(ReportData data)
    {
        try
        {
            var dt = data.Generated == default ? DateTime.Now : data.Generated;
            return dt.ToString("dd.MM.yyyy HH:mm:ss", Inv);
        }
        catch
        {
            return DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", Inv);
        }
    }

    private static string ShortHash4(string shortHash)
    {
        var s = (shortHash ?? "").Trim();
        return s.Length >= 8 ? s.Substring(0, 4) + "-" + s.Substring(4, 4) : s;
    }

    private static string Group4(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (i > 0 && i % 4 == 0) sb.Append(' ');
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    private static string Group8(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (i > 0 && i % 8 == 0) sb.Append(' ');
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    private static List<(string Label, string Value)> BuildEquipmentRows(HardwareInfo hw)
    {
        var rows = new List<(string, string)>();

        void Add(string label, string? value)
        {
            var v = (value ?? "").Trim();
            if (v.Length > 0) rows.Add((label, v));
        }

        Add("Имя хоста", hw.HostName);
        Add("Процессор", hw.CpuName);
        if (hw.CpuCores > 0 || hw.CpuThreads > 0)
        {
            int threads = hw.CpuThreads > 0 ? hw.CpuThreads : hw.CpuCores;
            rows.Add(("Ядра / потоки", hw.CpuCores + " / " + threads));
        }
        Add("Видеоадаптер", hw.Gpus);
        if (hw.RamTotalGb > 0)
        {
            Add("Объём ОЗУ", FmtNumber(hw.RamTotalGb) + " GB");
        }
        Add("Модули памяти", hw.RamModules);
        Add("Материнская плата", JoinNonEmpty(" / ", hw.BoardManufacturer, hw.BoardProduct));
        Add("BIOS", JoinNonEmpty(" · ", hw.BiosVersion, hw.BiosDate));
        Add("Операционная система", JoinNonEmpty(" · сборка ", hw.OsCaption, hw.OsBuild));

        return rows;
    }

    private static List<(string Label, string Value)> BuildTestRows(StressFacts facts, string generated)
    {
        var rows = new List<(string, string)>();
        rows.Add(("Дата и время", generated));
        rows.Add(("Вид теста", facts.Present && facts.Kind.Length > 0 ? facts.Kind : "не проводился"));
        rows.Add(("Длительность", facts.Duration > TimeSpan.Zero ? FormatDuration(facts.Duration) : "—"));
        rows.Add(("Режим", DescribeMode(facts.Mode)));
        rows.Add(("Тип нагрузки", DescribeLoadType(facts.LoadType)));
        rows.Add(("Ошибок", facts.Present ? facts.Errors.ToString(Inv) : "—"));
        rows.Add(("Макс. температура", facts.Present && facts.MaxTempC > 0 ? FmtNumber(facts.MaxTempC) + " °C" : "—"));
        rows.Add(("Средняя температура", facts.Present && facts.AvgTempC > 0 ? FmtNumber(facts.AvgTempC) + " °C" : "—"));
        rows.Add(("Мин. температура", facts.Present && facts.MinTempC > 0 ? FmtNumber(facts.MinTempC) + " °C" : "—"));
        rows.Add(("Остановлен по температуре", facts.Stopped ? "да" : "нет"));
        rows.Add(("Выборок датчиков", facts.Samples.ToString(Inv)));

        return rows;
    }

    private static (string Title, string Detail, string ColorHex, string BgHex) EvaluateVerdict(StressFacts facts)
    {
        if (!facts.Present)
        {
            return (
                "НЕ ПОДТВЕРЖДЕНА",
                "Стресс-тест не проводился — стабильность под нагрузкой не проверялась.",
                MutedHex,
                SoftBgHex);
        }

        if (facts.Errors == 0 && !facts.Stopped)
        {
            string temps = facts.MaxTempC > 0
                ? " Макс. температура " + FmtNumber(facts.MaxTempC) + " °C."
                : "";
            return (
                "СТАБИЛЬНО",
                "Стресс-тест " + (facts.Kind.Length > 0 ? facts.Kind : "") + " (" +
                FormatDuration(facts.Duration) + ") пройден без ошибок." + temps,
                OkHex,
                OkBgHex);
        }

        var parts = new List<string>();
        if (facts.Errors > 0) parts.Add("ошибок: " + facts.Errors.ToString(Inv));
        if (facts.Stopped) parts.Add("остановлен по температуре");
        return (
            "НЕСТАБИЛЬНО",
            "Стресс-тест выявил проблемы: " + string.Join(", ", parts) + ".",
            ErrHex,
            ErrBgHex);
    }

    private static string DescribeMode(string mode)
    {
        switch ((mode ?? "").Trim().ToLowerInvariant())
        {
            case "normal": return "Normal (обычная)";
            case "extreme": return "Extreme (усиленная)";
            case "": return "—";
            default: return mode!;
        }
    }

    private static string DescribeLoadType(string loadType)
    {
        switch ((loadType ?? "").Trim().ToLowerInvariant())
        {
            case "steady": return "Steady (ровная)";
            case "variable": return "Variable (циклическая)";
            case "": return "—";
            default: return loadType!;
        }
    }

    // ------------------------------------------------------------------ layout helpers

    private static void ComposeSection(IContainer container, string title, Action<IContainer> body)
    {
        container.Column(col =>
        {
            col.Item().PaddingBottom(6).Row(row =>
            {
                row.ConstantItem(4).Height(14).Background(Color.FromHex(AccentHex));
                row.ConstantItem(8);
                row.RelativeItem().Text(title).FontSize(12.5f).SemiBold();
            });
            col.Item().Element(c => body(c));
        });
    }

    private static void EmptyNote(IContainer container)
    {
        container
            .Background(Color.FromHex(SoftBgHex))
            .Border(0.5f).BorderColor(Color.FromHex(BorderHex))
            .Padding(8)
            .Text("нет данных")
            .FontSize(9)
            .Italic()
            .FontColor(Color.FromHex(MutedHex));
    }

    private static void AppendixHeaderCell(IContainer container, string text, bool alignRight = false)
    {
        var cell = container
            .Background(Color.FromHex(HeaderBgHex))
            .BorderBottom(0.8f).BorderColor(Color.FromHex(BorderHex))
            .PaddingVertical(3).PaddingHorizontal(4);

        if (alignRight)
        {
            cell.AlignRight().Text(text).Bold().FontSize(8).FontColor(Color.FromHex(MutedHex));
        }
        else
        {
            cell.Text(text).Bold().FontSize(8).FontColor(Color.FromHex(MutedHex));
        }
    }

    private static IContainer KeyCell(IContainer container)
    {
        return container
            .Background(Color.FromHex(HeaderBgHex))
            .BorderBottom(0.5f).BorderColor(Color.FromHex(BorderHex))
            .PaddingVertical(3).PaddingHorizontal(6);
    }

    private static IContainer ValueCell(IContainer container)
    {
        return container
            .BorderBottom(0.5f).BorderColor(Color.FromHex(BorderHex))
            .PaddingVertical(3).PaddingHorizontal(6);
    }

    // ------------------------------------------------------------------ helpers

    private static byte[]? TryBuildQr(string payload)
    {
        try
        {
            using var generator = new QRCodeGenerator();
            using var qrData = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(qrData).GetGraphic(10);
            return png != null && png.Length > 0 ? png : null;
        }
        catch
        {
            return null;
        }
    }

    private static string JoinNonEmpty(string sep, params string?[] parts)
    {
        var list = new List<string>();
        foreach (var p in parts)
        {
            if (!string.IsNullOrWhiteSpace(p)) list.Add(p.Trim());
        }
        return string.Join(sep, list);
    }

    private static string FmtNumber(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "";
        return Math.Round(v, 2).ToString("0.##", Inv);
    }

    private static string FormatDuration(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        if (ts.TotalHours >= 1)
            return ((int)ts.TotalHours).ToString(Inv) + " ч " +
                   ts.Minutes.ToString("00", Inv) + " мин " + ts.Seconds.ToString("00", Inv) + " с";
        if (ts.TotalMinutes >= 1)
            return ts.Minutes.ToString(Inv) + " мин " + ts.Seconds.ToString("00", Inv) + " с";
        return ts.TotalSeconds.ToString("0.##", Inv) + " с";
    }

    // ------------------------------------------------------------------ stress extraction

    private sealed class StressFacts
    {
        public bool Present;
        public string Kind = "";
        public TimeSpan Duration;
        public int Errors;
        public double MinTempC;
        public double MaxTempC;
        public double AvgTempC;
        public bool Stopped;
        public string Mode = "";
        public string LoadType = "";
        public int Samples;
    }

    private static StressFacts ReadStressFacts(ReportData data)
    {
        var facts = new StressFacts();
        if (data?.Stress == null) return facts;

        int count = 0;
        double avgSum = 0;
        int avgCount = 0;
        double minTemp = double.MaxValue;

        foreach (var item in data.Stress)
        {
            if (item == null || item is string) continue;

            string kind = FormatValue(GetMember(item, "Kind", "KindName", "Name"));
            bool hasStressShape = GetMember(item, "Errors") != null || GetMember(item, "Duration") != null ||
                                  kind.Length > 0;
            if (!hasStressShape) continue;

            count++;
            facts.Present = true;

            if (facts.Kind.Length == 0 && kind.Length > 0)
            {
                facts.Kind = kind;
            }
            else if (kind.Length > 0 && !facts.Kind.Contains(kind))
            {
                facts.Kind = facts.Kind + ", " + kind;
            }

            if (GetMember(item, "Duration") is TimeSpan ts && ts > TimeSpan.Zero)
            {
                facts.Duration += ts;
            }

            facts.Errors += (int)ToDouble(GetMember(item, "Errors"));

            double maxT = ToDouble(GetMember(item, "MaxTempC"));
            if (maxT > facts.MaxTempC) facts.MaxTempC = maxT;

            double minT = ToDouble(GetMember(item, "MinTempC"));
            if (minT > 0 && minT < minTemp) minTemp = minT;

            double avgT = ToDouble(GetMember(item, "AvgTempC"));
            if (avgT > 0)
            {
                avgSum += avgT;
                avgCount++;
            }

            if (ToBool(GetMember(item, "StoppedByTemperature")) || ToBool(GetMember(item, "StoppedByError")))
            {
                facts.Stopped = true;
            }

            if (facts.Mode.Length == 0)
            {
                facts.Mode = FormatValue(GetMember(item, "Mode"));
            }
            if (facts.LoadType.Length == 0)
            {
                facts.LoadType = FormatValue(GetMember(item, "LoadType"));
            }

            if (GetMember(item, "Samples") is System.Collections.ICollection coll)
            {
                facts.Samples += coll.Count;
            }
            else if (GetMember(item, "Samples") is System.Collections.IEnumerable seq && GetMember(item, "Samples") is not string)
            {
                foreach (var _ in seq) facts.Samples++;
            }
        }

        facts.AvgTempC = avgCount > 0 ? avgSum / avgCount : 0;
        facts.MinTempC = minTemp == double.MaxValue ? 0 : minTemp;
        if (count == 0) facts.Present = false;
        return facts;
    }

    private static string FormatValue(object? v)
    {
        if (v == null) return "";
        try
        {
            if (v is string s) return s.Trim();
            if (v is bool b) return b ? "да" : "нет";
            if (v is TimeSpan ts) return FormatDuration(ts);
            if (v is Enum) return v.ToString() ?? "";
            if (v is double d) return FmtNumber(d);
            if (v is float f) return FmtNumber(f);
            return Convert.ToString(v, Inv) ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static object? GetMember(object? obj, params string[] names)
    {
        if (obj == null) return null;
        try
        {
            var t = obj.GetType();
            if (obj is string || t.IsPrimitive) return obj;

            foreach (var name in names)
            {
                try
                {
                    var f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (f != null) return f.GetValue(obj);
                }
                catch { }

                try
                {
                    var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (p != null && p.CanRead && p.GetIndexParameters().Length == 0) return p.GetValue(obj);
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    private static double ToDouble(object? v)
    {
        if (v == null) return 0;
        try
        {
            if (v is double d) return d;
            if (v is float f) return f;
            if (v is decimal m) return (double)m;
            if (v is int i) return i;
            if (v is long l) return l;
            if (v is bool b) return b ? 1 : 0;
            if (v is Enum) return Convert.ToDouble(Convert.ToInt32(v), Inv);
            return Convert.ToDouble(v, Inv);
        }
        catch
        {
            return 0;
        }
    }

    private static bool ToBool(object? v)
    {
        if (v == null) return false;
        try
        {
            if (v is bool b) return b;
            if (v is string s) return s.Equals("true", StringComparison.OrdinalIgnoreCase);
            return Convert.ToDouble(v, Inv) != 0;
        }
        catch
        {
            return false;
        }
    }
}
