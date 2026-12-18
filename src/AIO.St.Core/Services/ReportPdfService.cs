using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using AIO.St.Core.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AIO.St.Core.Services;

/// <summary>
/// Generates a printable PDF report (QuestPDF) from <see cref="ReportData"/>:
/// hardware table, verdict, SMART, stress summary, PnP devices and event log digest.
/// </summary>
public static class ReportPdfService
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

    /// <summary>
    /// Builds the PDF and writes it to <paramref name="path"/> (creates parent directories).
    /// Errors are intentionally propagated to the caller.
    /// </summary>
    public static void SavePdf(ReportData data, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Не указан путь для PDF-отчёта.", nameof(path));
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

    /// <summary>Builds the QuestPDF document (also used for previews/render tests).</summary>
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
                page.Margin(28);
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

    // ------------------------------------------------------------------ document parts

    private static void ComposeHeader(IContainer container, ReportData data)
    {
        string generated;
        try
        {
            var dt = data.Generated == default ? DateTime.Now : data.Generated;
            generated = dt.ToString("dd.MM.yyyy HH:mm:ss", Inv);
        }
        catch
        {
            generated = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", Inv);
        }

        container
            .PaddingBottom(10)
            .BorderBottom(1.5f).BorderColor(Color.FromHex(AccentHex))
            .Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Text(t =>
                    {
                        t.Span("AIO-ST").FontSize(18).Bold().FontColor(Color.FromHex(AccentHex));
                        t.Span(" — отчёт о диагностике").FontSize(18).SemiBold();
                    });
                    row.ConstantItem(150).AlignRight().Text("Дата: " + generated)
                        .FontSize(9).FontColor(Color.FromHex(MutedHex));
                });
                col.Item().PaddingTop(2)
                    .Text("All-in-One Stress Test · аппаратная диагностика, SMART, журнал событий")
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
                row.RelativeItem().Text("AIO-ST · отчёт сформирован локально")
                    .FontSize(8).FontColor(Color.FromHex(MutedHex));
                row.ConstantItem(120).AlignRight().Text(t =>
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

        // Графики строим заранее: если данных нет — блок полностью пропускается.
        byte[]? tempChart = null;
        byte[]? benchChart = null;
        try { tempChart = ReportChartRenderer.TryRenderTemperatureChart(data); } catch { tempChart = null; }
        try { benchChart = ReportChartRenderer.TryRenderBenchmarkChart(data); } catch { benchChart = null; }
        var benchmarks = ReportChartRenderer.ExtractBenchmarks(data.Benchmarks);

        container.Column(col =>
        {
            col.Spacing(14);

            col.Item().Element(c => ComposeHardware(c, hw));
            col.Item().Element(c => ComposeVerdict(c, data.Verdict));
            col.Item().Element(c => ComposeSmart(c, data.Smart));
            col.Item().Element(c => ComposeStress(c, data.Stress));
            if (tempChart != null)
            {
                col.Item().ShowEntire().Element(c => ComposeTempChart(c, tempChart));
            }
            if (benchmarks.Count > 0 || benchChart != null)
            {
                col.Item().ShowEntire().Element(c => ComposeBenchmarks(c, benchmarks, benchChart));
            }
            col.Item().Element(c => ComposeDevices(c, hw));
            col.Item().Element(c => ComposeEvents(c, data.Events));
        });
    }

    private static void ComposeTempChart(IContainer container, byte[] png)
    {
        ComposeSection(container, "Температура во время стресс-теста", body =>
        {
            body.Column(col =>
            {
                col.Item().Image(png).FitWidth();
                col.Item().PaddingTop(4)
                    .Text("График построен по выборкам стресс-теста (температура CPU и GPU, °C).")
                    .FontSize(8).FontColor(Color.FromHex(MutedHex));
            });
        });
    }

    private static void ComposeBenchmarks(
        IContainer container,
        List<(string Name, double Score, string Unit)> benchmarks,
        byte[]? chartPng)
    {
        ComposeSection(container, "Бенчмарки", body =>
        {
            body.Column(col =>
            {
                if (chartPng != null)
                {
                    col.Item().Image(chartPng).FitWidth();
                    col.Item().PaddingBottom(6).Text(
                            "Номера на графике соответствуют строкам таблицы ниже; длина столбца — доля от максимума выборки.")
                        .FontSize(8).FontColor(Color.FromHex(MutedHex));
                }

                if (benchmarks.Count > 0)
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(26);
                            columns.RelativeColumn();
                            columns.ConstantColumn(90);
                            columns.ConstantColumn(70);
                        });

                        table.Header(header =>
                        {
                            header.Cell().Element(c => HeaderCell(c, "№"));
                            header.Cell().Element(c => HeaderCell(c, "Тест"));
                            header.Cell().Element(c => HeaderCell(c, "Результат", true));
                            header.Cell().Element(c => HeaderCell(c, "Ед."));
                        });

                        for (int i = 0; i < benchmarks.Count; i++)
                        {
                            var (name, score, unit) = benchmarks[i];
                            table.Cell().Element(ValueCell).Text((i + 1).ToString(Inv)).FontSize(8.5f);
                            table.Cell().Element(ValueCell).Text(name).FontSize(8.5f);
                            table.Cell().Element(ValueCellRight).Text(FmtNumber(score)).FontSize(8.5f);
                            table.Cell().Element(ValueCell).Text(string.IsNullOrWhiteSpace(unit) ? "—" : unit).FontSize(8.5f);
                        }
                    });
                }
            });
        });
    }

    // ------------------------------------------------------------------ sections

    private static void ComposeHardware(IContainer container, HardwareInfo hw)
    {
        ComposeSection(container, "Оборудование", body =>
        {
            var rows = BuildHardwareRows(hw);
            if (rows.Count == 0)
            {
                body.Element(EmptyNote);
                return;
            }

            body.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(140);
                    columns.RelativeColumn();
                });

                foreach (var (label, value) in rows)
                {
                    table.Cell().Element(KeyCell).Text(label);
                    table.Cell().Element(ValueCell).Text(value);
                }
            });
        });
    }

    private static List<(string Label, string Value)> BuildHardwareRows(HardwareInfo hw)
    {
        var rows = new List<(string, string)>();

        void Add(string label, string? value)
        {
            var v = (value ?? "").Trim();
            if (v.Length > 0)
            {
                rows.Add((label, v));
            }
        }

        Add("Имя хоста", hw.HostName);
        Add("Материнская плата", JoinNonEmpty(" / ", hw.BoardManufacturer, hw.BoardProduct));
        Add("BIOS", JoinNonEmpty(" · ", hw.BiosVersion, hw.BiosDate));
        Add("Процессор", hw.CpuName);
        if (hw.CpuCores > 0 || hw.CpuThreads > 0)
        {
            int threads = hw.CpuThreads > 0 ? hw.CpuThreads : hw.CpuCores;
            Add("Ядра / потоки", hw.CpuCores + " ядер / " + threads + " потоков");
        }
        if (hw.RamTotalGb > 0)
        {
            Add("Объём ОЗУ", FmtNumber(hw.RamTotalGb) + " GB");
        }
        Add("Модули памяти", hw.RamModules);
        Add("Диски", hw.Disks);
        Add("Графика", hw.Gpus);
        Add("Операционная система", JoinNonEmpty(" · сборка ", hw.OsCaption, hw.OsBuild));

        return rows;
    }

    private static void ComposeVerdict(IContainer container, List<string>? verdict)
    {
        ComposeSection(container, "Вердикт", body =>
        {
            body.Column(col =>
            {
                if (verdict == null || verdict.Count == 0)
                {
                    col.Item().Element(EmptyNote);
                    return;
                }

                int rendered = 0;
                foreach (var raw in verdict)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        continue;
                    }

                    string line = raw.Trim();
                    string statusLabel = ClassifyVerdict(line, out string statusColor);
                    rendered++;

                    col.Item().PaddingBottom(4).Row(row =>
                    {
                        row.ConstantItem(5).Background(Color.FromHex(statusColor));
                        row.ConstantItem(70).PaddingLeft(6).PaddingTop(3).PaddingBottom(3)
                            .Text(statusLabel).Bold().FontSize(8.5f).FontColor(Color.FromHex(statusColor));
                        row.RelativeItem().PaddingLeft(4).PaddingTop(3).PaddingBottom(3)
                            .Text(line).FontSize(9.5f);
                    });
                }

                if (rendered == 0)
                {
                    col.Item().Element(EmptyNote);
                }
            });
        });
    }

    private static string ClassifyVerdict(string line, out string colorHex)
    {
        string lower = line.ToLowerInvariant();

        bool hasWarnText = lower.Contains("предупрежд") && !lower.Contains("предупреждений нет") ||
                           lower.Contains("warn");

        bool hasErrors =
            lower.Contains("неисправ") ||
            lower.Contains("unhealth") ||
            lower.Contains("fail") ||
            lower.Contains("critical") ||
            lower.Contains("проблем") ||
            lower.Contains("stopped by temp") ||
            lower.Contains("остановлен по темп") ||
            HasNonZeroErrorCount(lower);

        if (hasErrors)
        {
            colorHex = ErrHex;
            return "ОШИБКА";
        }

        if (hasWarnText)
        {
            colorHex = WarnHex;
            return "ВНИМАНИЕ";
        }

        colorHex = OkHex;
        return "ОК";
    }

    private static bool HasNonZeroErrorCount(string lower)
    {
        // "2 ошибок" / "1 errors": число перед словом
        foreach (System.Text.RegularExpressions.Match m in
                 System.Text.RegularExpressions.Regex.Matches(lower, @"(\d+)\s*(?:ошиб|error)"))
        {
            if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out int n) && n != 0)
            {
                return true;
            }
        }

        // "ошибок 2" / "ошибки чтения/записи: 1/0" / "errors: 1": число после слова
        foreach (System.Text.RegularExpressions.Match m in
                 System.Text.RegularExpressions.Regex.Matches(lower, @"(?:ошиб|error)[a-zа-яё]*[^0-9]{0,30}(\d+)"))
        {
            if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, Inv, out int n) && n != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static void ComposeSmart(IContainer container, List<SmartInfo>? smart)
    {
        ComposeSection(container, "SMART", body =>
        {
            var list = new List<SmartInfo>();
            if (smart != null)
            {
                foreach (var d in smart)
                {
                    if (d != null)
                    {
                        list.Add(d);
                    }
                }
            }

            if (list.Count == 0)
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
                    columns.ConstantColumn(46);
                    columns.ConstantColumn(64);
                    columns.ConstantColumn(50);
                    columns.ConstantColumn(44);
                    columns.ConstantColumn(46);
                    columns.ConstantColumn(48);
                    columns.ConstantColumn(40);
                });

                table.Header(header =>
                {
                    header.Cell().Element(c => HeaderCell(c, "Модель"));
                    header.Cell().Element(c => HeaderCell(c, "Тип"));
                    header.Cell().Element(c => HeaderCell(c, "Размер, GB", true));
                    header.Cell().Element(c => HeaderCell(c, "Состояние"));
                    header.Cell().Element(c => HeaderCell(c, "Часы", true));
                    header.Cell().Element(c => HeaderCell(c, "Износ %", true));
                    header.Cell().Element(c => HeaderCell(c, "Ош. чт.", true));
                    header.Cell().Element(c => HeaderCell(c, "Ош. зап.", true));
                    header.Cell().Element(c => HeaderCell(c, "T °C", true));
                });

                foreach (var disk in list)
                {
                    string health = (disk.Health ?? "").Trim();

                    table.Cell().Element(ValueCell).Text(string.IsNullOrWhiteSpace(disk.Model) ? "—" : disk.Model);
                    table.Cell().Element(ValueCell).Text(string.IsNullOrWhiteSpace(disk.MediaType) ? "—" : disk.MediaType);
                    table.Cell().Element(ValueCellRight).Text(disk.SizeGb.ToString(Inv));
                    table.Cell().Element(c => BadgeCell(c, health.Length > 0 ? health : "Unknown", health));
                    table.Cell().Element(ValueCellRight).Text(disk.PowerOnHours.ToString(Inv));
                    table.Cell().Element(ValueCellRight).Text(disk.Wear.ToString(Inv));
                    table.Cell().Element(ValueCellRight).Text(disk.ReadErrors.ToString(Inv));
                    table.Cell().Element(ValueCellRight).Text(disk.WriteErrors.ToString(Inv));
                    table.Cell().Element(ValueCellRight).Text(disk.TemperatureC > 0 ? disk.TemperatureC.ToString(Inv) : "—");
                }
            });
        });
    }

    private static void ComposeStress(IContainer container, List<object>? stress)
    {
        ComposeSection(container, "Стресс-тест", body =>
        {
            var items = new List<object>();
            if (stress != null)
            {
                foreach (var s in stress)
                {
                    if (s != null)
                    {
                        items.Add(s);
                    }
                }
            }

            if (items.Count == 0)
            {
                body.Element(EmptyNote);
                return;
            }

            body.Column(col =>
            {
                int rendered = 0;
                foreach (var item in items)
                {
                    if (item is string text)
                    {
                        col.Item().PaddingBottom(6).Element(SoftBox).Text(text);
                        rendered++;
                        continue;
                    }

                    string kind = FormatValue(GetMember(item, "Kind", "KindName", "Name"));
                    string summary = FormatValue(GetMember(item, "Summary"));
                    bool stopped = ToBool(GetMember(item, "StoppedByTemperature"));
                    int errors = (int)ToDouble(GetMember(item, "Errors"));

                    var rows = new List<(string Label, string Value)>();
                    AddIfPresent(rows, "Длительность", FormatDuration(GetMember(item, "Duration")));
                    AddIfPresent(rows, "Ошибки", GetMember(item, "Errors") != null ? errors.ToString(Inv) : "");
                    AddIfPresent(rows, "Мин. температура", FormatTemp(GetMember(item, "MinTempC")));
                    AddIfPresent(rows, "Макс. температура", FormatTemp(GetMember(item, "MaxTempC")));
                    AddIfPresent(rows, "Средняя температура", FormatTemp(GetMember(item, "AvgTempC")));
                    AddIfPresent(rows, "Средняя загрузка CPU", FormatPercent(GetMember(item, "AvgCpuLoadPct")));
                    AddIfPresent(rows, "Средняя частота CPU", FormatClock(GetMember(item, "AvgCpuClockMhz")));
                    AddIfPresent(rows, "Пропускная способность",
                        FormatThroughput(GetMember(item, "ThroughputAvg"), GetMember(item, "ThroughputUnit")));
                    AddIfPresent(rows, "Остановлен по температуре", stopped ? "да" : "нет");

                    col.Item().PaddingBottom(8).Element(SoftBox).Column(itemCol =>
                    {
                        itemCol.Item().Row(row =>
                        {
                            row.RelativeItem().Text(t =>
                            {
                                t.Span(kind.Length > 0 ? kind : "Стресс-тест").Bold().FontSize(10);
                            });
                            row.ConstantItem(170).AlignRight().Text(status =>
                            {
                                status.Span(errors > 0 ? "Ошибки: " + errors.ToString(Inv) : "Ошибок нет")
                                    .FontSize(8.5f).Bold()
                                    .FontColor(Color.FromHex(errors > 0 ? ErrHex : OkHex));
                                if (stopped)
                                {
                                    status.Span(" · остановлен по температуре").FontSize(8.5f).Bold()
                                        .FontColor(Color.FromHex(ErrHex));
                                }
                            });
                        });

                        if (summary.Length > 0)
                        {
                            itemCol.Item().PaddingTop(3).Text(summary).FontSize(9).FontColor(Color.FromHex(MutedHex));
                        }

                        if (rows.Count > 0)
                        {
                            itemCol.Item().PaddingTop(6).Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.ConstantColumn(160);
                                    columns.RelativeColumn();
                                });
                                foreach (var (label, value) in rows)
                                {
                                    table.Cell().Element(KeyCell).Text(label);
                                    table.Cell().Element(ValueCell).Text(value);
                                }
                            });
                        }
                    });
                    rendered++;
                }

                if (rendered == 0)
                {
                    col.Item().Element(EmptyNote);
                }
            });
        });
    }

    private static void ComposeDevices(IContainer container, HardwareInfo hw)
    {
        ComposeSection(container, "Устройства (PnP)", body =>
        {
            var lines = SplitList(hw.Devices);
            if (lines.Count == 0)
            {
                body.Element(EmptyNote);
                return;
            }

            body.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                });

                table.Header(header =>
                {
                    header.Cell().Element(c => HeaderCell(c, "Class | Устройство | Статус"));
                });

                foreach (var line in lines)
                {
                    table.Cell().Element(ValueCell).Text(line).FontSize(8.5f);
                }
            });
        });
    }

    private static void ComposeEvents(IContainer container, EventSummary? ev)
    {
        ComposeSection(container, "Журнал событий", body =>
        {
            var summary = ev ?? new EventSummary();
            var items = new List<EventItem>();
            if (summary.Items != null)
            {
                foreach (var it in summary.Items)
                {
                    if (it != null)
                    {
                        items.Add(it);
                    }
                }
            }

            var providers = new List<string>();
            if (summary.TopProviders != null)
            {
                foreach (var p in summary.TopProviders)
                {
                    if (!string.IsNullOrWhiteSpace(p))
                    {
                        providers.Add(p.Trim());
                    }
                }
            }

            bool hasData = summary.TotalErrors > 0 || summary.TotalWarnings > 0 ||
                           summary.WheaErrors > 0 || items.Count > 0 || providers.Count > 0 ||
                           (summary.Groups != null && summary.Groups.Count > 0);
            if (!hasData)
            {
                body.Element(EmptyNote);
                return;
            }

            body.Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.Spacing(8);
                    StatCard(row, "Ошибки", summary.TotalErrors.ToString(Inv), summary.TotalErrors > 0 ? ErrHex : OkHex);
                    StatCard(row, "Предупреждения", summary.TotalWarnings.ToString(Inv),
                        summary.TotalWarnings > 0 ? WarnHex : OkHex);
                    StatCard(row, "Событий в списке", items.Count.ToString(Inv), AccentHex);
                });

                if (providers.Count > 0)
                {
                    col.Item().PaddingTop(8).Text("Топ источников").Bold().FontSize(9).FontColor(Color.FromHex(MutedHex));
                    col.Item().PaddingTop(3).Text(string.Join("   ·   ", providers)).FontSize(9);
                }

                col.Item().PaddingTop(8).Text(
                        summary.WheaErrors > 0
                            ? $"Аппаратные ошибки WHEA: {summary.WheaErrors}"
                            : "Аппаратные ошибки WHEA: 0 (нет)")
                    .FontSize(9).SemiBold()
                    .FontColor(Color.FromHex(summary.WheaErrors > 0 ? ErrHex : OkHex));

                if (summary.Groups != null && summary.Groups.Count > 0)
                {
                    col.Item().PaddingTop(6).Text("Группы событий (топ-3)").Bold().FontSize(9)
                        .FontColor(Color.FromHex(MutedHex));
                    int shownGroups = 0;
                    foreach (var g in summary.Groups)
                    {
                        if (g == null) continue;
                        if (shownGroups >= 3) break;
                        col.Item().PaddingTop(2).Text(
                                $"{g.Provider} — {g.Count} — {g.Explanation}")
                            .FontSize(8.5f);
                        shownGroups++;
                    }
                }

                if (items.Count > 0)
                {
                    const int maxItems = 25;
                    int shown = Math.Min(items.Count, maxItems);

                    col.Item().PaddingTop(8).Text(shown < items.Count
                            ? $"Последние события (показано {shown} из {items.Count})"
                            : "Последние события")
                        .Bold().FontSize(9).FontColor(Color.FromHex(MutedHex));

                    col.Item().PaddingTop(4).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(92);
                            columns.ConstantColumn(96);
                            columns.ConstantColumn(56);
                            columns.RelativeColumn();
                        });

                        table.Header(header =>
                        {
                            header.Cell().Element(c => HeaderCell(c, "Время"));
                            header.Cell().Element(c => HeaderCell(c, "Источник"));
                            header.Cell().Element(c => HeaderCell(c, "Уровень"));
                            header.Cell().Element(c => HeaderCell(c, "Сообщение"));
                        });

                        for (int i = 0; i < shown; i++)
                        {
                            var item = items[i];
                            string time;
                            try
                            {
                                time = item.Time == default
                                    ? "—"
                                    : item.Time.ToString("dd.MM.yyyy HH:mm:ss", Inv);
                            }
                            catch
                            {
                                time = "—";
                            }

                            string message = (item.Message ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                            if (message.Length > 300)
                            {
                                message = message.Substring(0, 297) + "...";
                            }

                            table.Cell().Element(ValueCell).Text(time).FontSize(8);
                            table.Cell().Element(ValueCell)
                                .Text(string.IsNullOrWhiteSpace(item.Provider) ? "—" : item.Provider).FontSize(8);
                            table.Cell().Element(c => LevelBadgeCell(c, item.Level));
                            table.Cell().Element(ValueCell).Text(message.Length > 0 ? message : "—").FontSize(8);
                        }
                    });
                }
            });
        });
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

    private static IContainer SoftBox(IContainer container)
    {
        return container
            .Background(Color.FromHex(SoftBgHex))
            .Border(0.5f).BorderColor(Color.FromHex(BorderHex))
            .Padding(10);
    }

    private static void StatCard(RowDescriptor row, string label, string value, string colorHex)
    {
        row.RelativeItem()
            .Background(Color.FromHex(SoftBgHex))
            .Border(0.5f).BorderColor(Color.FromHex(BorderHex))
            .Padding(8)
            .Column(col =>
            {
                col.Item().Text(value).FontSize(16).Bold().FontColor(Color.FromHex(colorHex));
                col.Item().Text(label).FontSize(8).FontColor(Color.FromHex(MutedHex));
            });
    }

    private static void HeaderCell(IContainer container, string text, bool alignRight = false)
    {
        var cell = container
            .Background(Color.FromHex(HeaderBgHex))
            .BorderBottom(0.8f).BorderColor(Color.FromHex(BorderHex))
            .PaddingVertical(4).PaddingHorizontal(4);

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
            .Background(Color.FromHex(SoftBgHex))
            .BorderBottom(0.5f).BorderColor(Color.FromHex(BorderHex))
            .PaddingVertical(4).PaddingHorizontal(6);
    }

    private static IContainer ValueCell(IContainer container)
    {
        return container
            .BorderBottom(0.5f).BorderColor(Color.FromHex(BorderHex))
            .PaddingVertical(4).PaddingHorizontal(6);
    }

    private static IContainer ValueCellRight(IContainer container)
    {
        return container
            .BorderBottom(0.5f).BorderColor(Color.FromHex(BorderHex))
            .PaddingVertical(4).PaddingHorizontal(4)
            .AlignRight();
    }

    private static void BadgeCell(IContainer container, string text, string health)
    {
        string hex;
        string bg;
        if (string.IsNullOrWhiteSpace(health))
        {
            hex = MutedHex;
            bg = SoftBgHex;
        }
        else if (health.Equals("OK", StringComparison.OrdinalIgnoreCase) ||
                 health.Equals("Healthy", StringComparison.OrdinalIgnoreCase) ||
                 health.Equals("Good", StringComparison.OrdinalIgnoreCase))
        {
            hex = OkHex;
            bg = OkBgHex;
        }
        else if (health.IndexOf("warn", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            hex = WarnHex;
            bg = WarnBgHex;
        }
        else
        {
            hex = ErrHex;
            bg = ErrBgHex;
        }

        container
            .Background(Color.FromHex(bg))
            .BorderBottom(0.5f).BorderColor(Color.FromHex(BorderHex))
            .PaddingVertical(4).PaddingHorizontal(4)
            .Text(text).FontSize(8).Bold().FontColor(Color.FromHex(hex));
    }

    private static void LevelBadgeCell(IContainer container, int level)
    {
        string hex;
        string bg;
        if (level == 1 || level == 2)
        {
            hex = ErrHex;
            bg = ErrBgHex;
        }
        else if (level == 3)
        {
            hex = WarnHex;
            bg = WarnBgHex;
        }
        else
        {
            hex = MutedHex;
            bg = SoftBgHex;
        }

        container
            .Background(Color.FromHex(bg))
            .BorderBottom(0.5f).BorderColor(Color.FromHex(BorderHex))
            .PaddingVertical(4).PaddingHorizontal(4)
            .AlignCenter()
            .Text(LevelLabel(level)).FontSize(8).Bold().FontColor(Color.FromHex(hex));
    }

    private static string LevelLabel(int level)
    {
        return level switch
        {
            1 => "Ошибка",
            2 => "Крит.",
            3 => "Предупр.",
            _ => level.ToString(Inv),
        };
    }

    private static List<string> SplitList(string? value)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(value))
        {
            return list;
        }

        foreach (var chunk in value.Replace("\r\n", "\n").Split(new[] { '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = chunk.Trim();
            if (t.Length > 0)
            {
                list.Add(t);
            }
        }
        return list;
    }

    private static string JoinNonEmpty(string sep, params string?[] parts)
    {
        var list = new List<string>();
        foreach (var p in parts)
        {
            if (!string.IsNullOrWhiteSpace(p))
            {
                list.Add(p.Trim());
            }
        }
        return string.Join(sep, list);
    }

    private static void AddIfPresent(List<(string Label, string Value)> rows, string label, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            rows.Add((label, value!));
        }
    }

    // ------------------------------------------------------------------ formatting

    private static string FmtNumber(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v))
        {
            return "";
        }
        return Math.Round(v, 2).ToString("0.##", Inv);
    }

    private static string FormatValue(object? v)
    {
        if (v == null) return "";
        try
        {
            if (v is string s) return s;
            if (v is bool b) return b ? "да" : "нет";
            if (v is TimeSpan ts) return FormatDuration(ts);
            if (v is double d) return FmtNumber(d);
            if (v is float f) return FmtNumber(f);
            if (v is decimal m) return FmtNumber((double)m);
            if (v is Enum) return v.ToString() ?? "";
            return Convert.ToString(v, Inv) ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string FormatDuration(object? v)
    {
        if (v == null) return "";
        if (v is TimeSpan ts)
        {
            if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
            if (ts.TotalHours >= 1)
                return ((int)ts.TotalHours).ToString(Inv) + " ч " +
                       ts.Minutes.ToString("00", Inv) + " мин " + ts.Seconds.ToString("00", Inv) + " с";
            if (ts.TotalMinutes >= 1)
                return ts.Minutes.ToString(Inv) + " мин " + ts.Seconds.ToString("00", Inv) + " с";
            return ts.TotalSeconds.ToString("0.##", Inv) + " с";
        }
        return FormatValue(v);
    }

    private static string FormatTemp(object? v)
    {
        if (v == null) return "";
        double d = ToDouble(v);
        if (double.IsNaN(d) || double.IsInfinity(d)) return "";
        return FmtNumber(d) + " °C";
    }

    private static string FormatPercent(object? v)
    {
        if (v == null) return "";
        double d = ToDouble(v);
        if (double.IsNaN(d) || double.IsInfinity(d)) return "";
        return FmtNumber(d) + " %";
    }

    private static string FormatClock(object? v)
    {
        if (v == null) return "";
        double d = ToDouble(v);
        if (double.IsNaN(d) || double.IsInfinity(d)) return "";
        return FmtNumber(d) + " MHz";
    }

    private static string FormatThroughput(object? avg, object? unit)
    {
        if (avg == null) return "";
        double d = ToDouble(avg);
        if (double.IsNaN(d) || double.IsInfinity(d)) return "";
        string u = FormatValue(unit);
        return (FmtNumber(d) + (u.Length > 0 ? " " + u : "")).Trim();
    }

    // ------------------------------------------------------------------ reflection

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
