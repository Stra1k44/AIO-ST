using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

/// <summary>
/// Builds an AI-oriented diagnostic report. Markdown output embeds a ready-to-use
/// Russian prompt, structured sections and escaped table cells; JSON output is
/// camelCase System.Text.Json. Existing ReportData stores stress/benchmark objects
/// as <see cref="object"/> (Core cannot reference the Stress assembly), so those
/// items are read by their contract member names through reflection.
/// </summary>
public sealed class AiReportBuilder : IAiReportBuilder
{
    private static readonly string AppVersion = ResolveAppVersion();
    private const int MaxEventRows = 15;
    private const int MaxMessageChars = 200;
    private const int MaxSeriesPoints = 40;
    private const int EventsDays = 7;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// Product version from the running entry assembly (AIO-ST.exe is 1.0.0). Under a test
    /// host the entry assembly is not AIO-ST, so try the app assembly and fall back to 1.0.0.
    /// </summary>
    private static string ResolveAppVersion()
    {
        try
        {
            var entry = Assembly.GetEntryAssembly();
            string entryName = entry?.GetName().Name ?? "";
            if (entry != null
                && (entryName.Equals("AIO.St.App", StringComparison.OrdinalIgnoreCase)
                    || entryName.StartsWith("AIO-ST", StringComparison.OrdinalIgnoreCase)
                    || entryName.StartsWith("AIO.St", StringComparison.OrdinalIgnoreCase)))
            {
                var v = entry.GetName().Version;
                if (v != null) return v.ToString(3);
            }

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var name = asm.GetName().Name ?? "";
                if (name.Equals("AIO.St.App", StringComparison.OrdinalIgnoreCase))
                {
                    var v = asm.GetName().Version;
                    if (v != null) return v.ToString(3);
                }
            }
        }
        catch { }
        return "1.0.0";
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    // ------------------------------------------------------------------ public API

    public string BuildMarkdown(ReportData data)
    {
        try
        {
            data ??= new ReportData();
            var sb = new StringBuilder(16 * 1024);

            AppendHeader(sb, data);
            AppendAiInstructions(sb);
            AppendSystem(sb, data);
            AppendBatteryMd(sb, data);
            AppendDevices(sb, data);
            AppendDrivers(sb, data);
            AppendSmart(sb, data);
            AppendEvents(sb, data);
            AppendStress(sb, data);
            AppendBenchmarks(sb, data);
            AppendVerdictDetails(sb, data);
            AppendSensorsMd(sb, data);
            AppendUnavailable(sb, data);
            AppendFooter(sb);

            return sb.ToString();
        }
        catch (Exception ex)
        {
            Warn("BuildMarkdown", ex);
            return MinimalMarkdown();
        }
    }

    public string BuildJson(ReportData data)
    {
        try
        {
            data ??= new ReportData();
            var hw = data.Hardware ?? new HardwareInfo();
            var ev = data.Events ?? new EventSummary();

            var smart = new List<object>();
            if (data.Smart != null)
            {
                foreach (var disk in data.Smart)
                {
                    if (disk == null) continue;
                    smart.Add(new
                    {
                        Model = disk.Model ?? "",
                        MediaType = disk.MediaType ?? "",
                        SizeGb = disk.SizeGb,
                        Health = disk.Health ?? "",
                        PowerOnHours = disk.PowerOnHours,
                        Wear = disk.Wear,
                        ReadErrors = disk.ReadErrors,
                        WriteErrors = disk.WriteErrors,
                        TemperatureC = disk.TemperatureC,
                    });
                }
            }

            var topProviders = new List<string>();
            if (ev.TopProviders != null)
            {
                foreach (var p in ev.TopProviders)
                {
                    if (p != null) topProviders.Add(p);
                }
            }

            var eventItems = new List<object>();
            if (ev.Items != null)
            {
                foreach (var item in ev.Items)
                {
                    if (item == null) continue;
                    eventItems.Add(new
                    {
                        Time = item.Time,
                        Provider = item.Provider ?? "",
                        Level = item.Level,
                        Message = item.Message ?? "",
                    });
                }
            }

            var eventGroups = new List<object>();
            if (ev.Groups != null)
            {
                foreach (var g in ev.Groups)
                {
                    if (g == null) continue;
                    eventGroups.Add(new
                    {
                        Provider = g.Provider ?? "",
                        Count = g.Count,
                        Errors = g.Errors,
                        Warnings = g.Warnings,
                        Explanation = g.Explanation ?? "",
                        Sample = g.Sample ?? "",
                    });
                }
            }

            var stress = new List<object>();
            foreach (var view in ReadStressList(data.Stress))
            {
                var samples = new List<object>();
                foreach (var s in view.Samples)
                {
                    samples.Add(new
                    {
                        Seconds = s.Seconds,
                        CpuLoadPct = s.CpuLoadPct,
                        CpuTempC = s.CpuTempC,
                        CpuClockMhz = s.CpuClockMhz,
                        CpuPowerW = s.CpuPowerW,
                        GpuLoadPct = s.GpuLoadPct,
                        GpuTempC = s.GpuTempC,
                        RamUsedPct = s.RamUsedPct,
                        ThroughputMbps = s.ThroughputMbps,
                    });
                }

                stress.Add(new
                {
                    Kind = view.KindRaw,
                    DurationSec = view.Duration.TotalSeconds,
                    Errors = view.Errors,
                    MinTempC = view.MinTempC,
                    MaxTempC = view.MaxTempC,
                    AvgTempC = view.AvgTempC,
                    AvgCpuLoadPct = view.AvgCpuLoadPct,
                    AvgCpuClockMhz = view.AvgCpuClockMhz,
                    ThroughputAvg = view.ThroughputAvg,
                    ThroughputUnit = view.ThroughputUnit,
                    StoppedByTemperature = view.StoppedByTemperature,
                    Samples = samples,
                });
            }

            var benchmarks = new List<object>();
            foreach (var view in ReadBenchmarkList(data.Benchmarks))
            {
                benchmarks.Add(new
                {
                    Name = view.Name,
                    Score = view.Score,
                    Unit = view.Unit,
                    Details = view.Details,
                });
            }

            var verdictDetails = new List<object>();
            if (data.VerdictDetails != null)
            {
                foreach (var v in data.VerdictDetails)
                {
                    if (v == null) continue;
                    verdictDetails.Add(new
                    {
                        Area = v.Area ?? "",
                        Status = v.Status ?? "",
                        Title = v.Title ?? "",
                        Detail = v.Detail ?? "",
                    });
                }
            }

            var sensors = new List<object>();
            if (data.Sensors != null)
            {
                foreach (var s in data.Sensors)
                {
                    if (s == null) continue;
                    sensors.Add(new
                    {
                        Hardware = s.Hardware ?? "",
                        Kind = s.Kind.ToString(),
                        Name = s.Name ?? "",
                        Value = s.Value,
                        Unit = s.Unit ?? "",
                    });
                }
            }

            var ramModules = new List<object>();
            if (hw.RamModuleList != null)
            {
                foreach (var m in hw.RamModuleList)
                {
                    if (m == null) continue;
                    ramModules.Add(new
                    {
                        DeviceLocator = m.DeviceLocator ?? "",
                        BankLabel = m.BankLabel ?? "",
                        CapacityGb = m.CapacityGb,
                        Speed = m.Speed,
                        ConfiguredClockSpeed = m.ConfiguredClockSpeed,
                        Manufacturer = m.Manufacturer ?? "",
                        PartNumber = m.PartNumber ?? "",
                        SerialNumber = m.SerialNumber ?? "",
                        SmbiosMemoryType = m.SmbiosMemoryType,
                        MemoryType = m.MemoryType ?? "",
                        Timings = m.Timings ?? "",
                    });
                }
            }

            var battery = hw.BatteryInfo ?? new BatteryInfo();

            var root = new
            {
                Generated = data.Generated == default ? DateTime.Now : data.Generated,
                App = "AIO-ST",
                Hardware = new
                {
                    BoardManufacturer = hw.BoardManufacturer ?? "",
                    BoardProduct = hw.BoardProduct ?? "",
                    BiosVersion = hw.BiosVersion ?? "",
                    BiosDate = hw.BiosDate ?? "",
                    CpuName = hw.CpuName ?? "",
                    CpuCores = hw.CpuCores,
                    CpuThreads = hw.CpuThreads,
                    RamTotalGb = hw.RamTotalGb,
                    RamModules = hw.RamModules ?? "",
                    RamSummary = hw.RamSummary ?? "",
                    RamModulesList = ramModules,
                    Battery = new
                    {
                        Present = battery.Present,
                        Name = battery.Name ?? "",
                        Manufacturer = battery.Manufacturer ?? "",
                        ChargePct = battery.ChargePct,
                        HealthPct = battery.HealthPct,
                        WearPct = battery.WearPct,
                        Status = battery.Status ?? "",
                        StatusCode = battery.StatusCode,
                        DesignCapacity = battery.DesignCapacity,
                        FullChargeCapacity = battery.FullChargeCapacity,
                        CycleCount = battery.CycleCount,
                        Voltage = battery.Voltage,
                    },
                    Disks = hw.Disks ?? "",
                    Gpus = hw.Gpus ?? "",
                    OsCaption = hw.OsCaption ?? "",
                    OsBuild = hw.OsBuild ?? "",
                    HostName = hw.HostName ?? "",
                    Devices = hw.Devices ?? "",
                    ProblemDevices = hw.ProblemDevices ?? "",
                    Drivers = hw.Drivers ?? "",
                },
                Smart = smart,
                Events = new
                {
                    TotalErrors = ev.TotalErrors,
                    TotalWarnings = ev.TotalWarnings,
                    WheaErrors = ev.WheaErrors,
                    TopProviders = topProviders,
                    Groups = eventGroups,
                    Items = eventItems,
                },
                Stress = stress,
                Benchmarks = benchmarks,
                VerdictDetails = verdictDetails,
                Sensors = sensors,
            };

            return JsonSerializer.Serialize(root, JsonOpts);
        }
        catch (Exception ex)
        {
            Warn("BuildJson", ex);
            return "{\"generated\":null,\"app\":\"AIO-ST\",\"hardware\":{},\"smart\":[],\"events\":{\"totalErrors\":0,\"totalWarnings\":0,\"wheaErrors\":0,\"topProviders\":[],\"groups\":[],\"items\":[]},\"stress\":[],\"benchmarks\":[]}";
        }
    }

    public void Save(ReportData data, string path, bool json = false)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            bool asJson = json || string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase);
            string content = asJson ? BuildJson(data) : BuildMarkdown(data);

            string full;
            try { full = Path.GetFullPath(path); }
            catch { full = path; }

            try
            {
                var dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch { }

            File.WriteAllText(full, content, new UTF8Encoding(false));
        }
        catch (Exception ex) { Warn("Save", ex); }
    }

    // ------------------------------------------------------------------ markdown sections

    private static void AppendHeader(StringBuilder sb, ReportData data)
    {
        DateTime generated;
        try { generated = data.Generated == default ? DateTime.Now : data.Generated; }
        catch { generated = DateTime.Now; }

        sb.Append("# AIO-ST Diagnostic Report\n\n");
        sb.Append("Сформирован: ").Append(generated.ToString("yyyy-MM-dd HH:mm:ss", Inv)).Append("\n\n");
    }

    private static void AppendAiInstructions(StringBuilder sb)
    {
        sb.Append("<!-- ai-instructions -->\n");
        sb.Append("Ты — опытный инженер-диагност ПК. Ниже отчёт AIO-ST (железо, SMART, журнал событий, стресс-тесты, бенчмарки). ");
        sb.Append("Проанализируй и ответь по-русски: 1) признаки неисправности (перегрев, троттлинг, ошибки тестов, деградация диска, нестабильность питания/сети) с цифрами; ");
        sb.Append("2) насколько данным можно верить (чего не хватает); 3) что проверить/сделать дальше. Не выдумывай отсутствующих данных.\n");
        sb.Append("<!-- /ai-instructions -->\n\n");
    }

    private static void AppendSystem(StringBuilder sb, ReportData data)
    {
        var hw = data.Hardware ?? new HardwareInfo();

        sb.Append("## Система\n\n");
        sb.Append("| Параметр | Значение |\n");
        sb.Append("|---|---|\n");

        string board = JoinNonEmpty(" / ", hw.BoardManufacturer, hw.BoardProduct);
        string bios = JoinNonEmpty(" · ", hw.BiosVersion, hw.BiosDate);
        string os = JoinNonEmpty(" · build ", hw.OsCaption, hw.OsBuild);

        string cpu = hw.CpuName ?? "";
        if (hw.CpuCores > 0 || hw.CpuThreads > 0)
        {
            string specs = hw.CpuCores > 0 ? hw.CpuCores.ToString(Inv) + " ядер" : "";
            string threads = hw.CpuThreads > 0 ? hw.CpuThreads.ToString(Inv) + " потоков" : "";
            string both = JoinNonEmpty(" / ", specs, threads);
            if (both.Length > 0) cpu = cpu.Length > 0 ? cpu + " (" + both + ")" : both;
        }

        string ram = hw.RamTotalGb > 0 ? FormatNumber(hw.RamTotalGb) + " GB" : "";
        string ramLine = ram;
        if (!string.IsNullOrWhiteSpace(hw.RamModules))
        {
            ramLine = ramLine.Length > 0 ? ramLine + " — " + hw.RamModules.Trim() : hw.RamModules.Trim();
        }

        MdRow(sb, "Хост", hw.HostName);
        MdRow(sb, "ОС", os);
        MdRow(sb, "Плата", board);
        MdRow(sb, "BIOS", bios);
        MdRow(sb, "CPU", cpu);
        MdRow(sb, "ОЗУ", ramLine);
        if (!string.IsNullOrWhiteSpace(hw.RamSummary))
            MdRow(sb, "ОЗУ (сводка)", hw.RamSummary);
        MdRow(sb, "Диски", hw.Disks);
        MdRow(sb, "Видео", hw.Gpus);
        sb.Append('\n');

        AppendRamModulesMd(sb, hw);
    }

    private static void AppendRamModulesMd(StringBuilder sb, HardwareInfo hw)
    {
        var list = hw.RamModuleList;
        if (list == null || list.Count == 0) return;

        sb.Append("### Модули памяти\n\n");
        sb.Append("| Слот | Банк | ГБ | Заявл., МГц | Рабочая, МГц | Тип | Производитель | PartNumber | Серийный № |\n");
        sb.Append("|---|---|---:|---:|---:|---|---|---|---|\n");
        foreach (var m in list)
        {
            if (m == null) continue;
            sb.Append("| ").Append(Cell(m.DeviceLocator))
              .Append(" | ").Append(Cell(string.IsNullOrWhiteSpace(m.BankLabel) ? "—" : m.BankLabel))
              .Append(" | ").Append(Cell(m.CapacityGb > 0 ? FormatNumber(m.CapacityGb) : "—"))
              .Append(" | ").Append(Cell(m.Speed > 0 ? m.Speed.ToString(Inv) : "—"))
              .Append(" | ").Append(Cell(m.ConfiguredClockSpeed > 0 ? m.ConfiguredClockSpeed.ToString(Inv) : "—"))
              .Append(" | ").Append(Cell(string.IsNullOrWhiteSpace(m.MemoryType) ? "—" : m.MemoryType))
              .Append(" | ").Append(Cell(string.IsNullOrWhiteSpace(m.Manufacturer) ? "—" : m.Manufacturer))
              .Append(" | ").Append(Cell(string.IsNullOrWhiteSpace(m.PartNumber) ? "—" : m.PartNumber))
              .Append(" | ").Append(Cell(string.IsNullOrWhiteSpace(m.SerialNumber) ? "—" : m.SerialNumber))
              .Append(" |\n");
        }
        sb.Append('\n');
        sb.Append(Esc(BatteryMemoryParser.TimingsUnavailable)).Append(".\n\n");
    }

    private static void AppendBatteryMd(StringBuilder sb, ReportData data)
    {
        var b = data?.Hardware?.BatteryInfo;
        if (b == null || !b.Present) return;

        sb.Append("## Батарея\n\n");
        sb.Append("| Параметр | Значение |\n");
        sb.Append("|---|---|\n");
        MdRow(sb, "Модель", b.Name);
        MdRow(sb, "Производитель", b.Manufacturer);
        MdRow(sb, "Заряд", b.ChargePct.HasValue ? FormatNumber(b.ChargePct.Value) + " %" : "");
        MdRow(sb, "Износ", b.WearPct.HasValue ? FormatNumber(b.WearPct.Value) + " %" : "");
        MdRow(sb, "Остаточная ёмкость", b.HealthPct.HasValue ? FormatNumber(b.HealthPct.Value) + " %" : "");
        MdRow(sb, "Статус", b.Status);
        MdRow(sb, "Проектная ёмкость", FormatCapacityMd(b.DesignCapacity));
        MdRow(sb, "Полная ёмкость", FormatCapacityMd(b.FullChargeCapacity));
        if (b.CycleCount > 0) MdRow(sb, "Циклы заряда", b.CycleCount.ToString(Inv));
        MdRow(sb, "Напряжение", b.Voltage.HasValue ? FormatNumber(b.Voltage.Value) + " В" : "");
        sb.Append('\n');
    }

    private static string FormatCapacityMd(long mWh)
    {
        if (mWh <= 0) return "";
        return mWh.ToString(Inv) + " мВт·ч (" + FormatNumber(mWh / 1000.0) + " Вт·ч)";
    }

    private static void AppendDevices(StringBuilder sb, ReportData data)
    {
        var hw = data.Hardware ?? new HardwareInfo();
        sb.Append("## Устройства\n\n");

        var devices = SplitList(hw.Devices);
        var problems = SplitList(hw.ProblemDevices);

        if (devices.Count == 0 && problems.Count == 0)
        {
            sb.Append("Нет данных.\n\n");
            return;
        }

        if (devices.Count > 0)
        {
            sb.Append("| Class | Устройство | Статус |\n");
            sb.Append("|---|---|---|\n");
            foreach (var raw in devices)
            {
                var parts = SplitParts(raw);
                string cls = parts.Count > 0 ? parts[0] : "";
                string name = parts.Count > 1 ? parts[1] : "";
                string status = parts.Count > 2 ? parts[2] : "";
                sb.Append("| ").Append(Cell(cls))
                  .Append(" | ").Append(Cell(name))
                  .Append(" | ").Append(Cell(status))
                  .Append(" |\n");
            }
            sb.Append('\n');
        }
        else
        {
            sb.Append("Устройства: нет данных.\n\n");
        }

        if (problems.Count > 0)
        {
            sb.Append("Проблемные устройства: ");
            var brief = new List<string>();
            for (int i = 0; i < problems.Count && i < 10; i++)
            {
                var parts = SplitParts(problems[i]);
                string cls = parts.Count > 0 ? parts[0] : "";
                string name = parts.Count > 1 ? parts[1] : "";
                string code = parts.Count > 2 ? parts[2] : "";
                brief.Add(Esc((cls + " | " + name + " (код " + code + ")").Trim()));
            }
            sb.Append(string.Join("; ", brief));
            if (problems.Count > brief.Count) sb.Append("; … ещё ").Append((problems.Count - brief.Count).ToString(Inv));
            sb.Append("\n\n");
        }
    }

    private const int MaxDriverRows = 40;

    private static void AppendDrivers(StringBuilder sb, ReportData data)
    {
        var hw = data.Hardware ?? new HardwareInfo();
        sb.Append("## Драйверы\n\n");

        var drivers = SplitList(hw.Drivers);
        if (drivers.Count == 0)
        {
            sb.Append("Нет данных.\n\n");
            return;
        }

        sb.Append("| Устройство | Версия | Поставщик | Дата |\n");
        sb.Append("|---|---|---|---|\n");
        int rendered = 0;
        foreach (var raw in drivers)
        {
            if (rendered >= MaxDriverRows) break;
            var parts = SplitParts(raw);
            string name = parts.Count > 0 ? parts[0] : "";
            string version = parts.Count > 1 ? parts[1] : "";
            string provider = parts.Count > 2 ? parts[2] : "";
            string date = parts.Count > 3 ? parts[3] : "";
            sb.Append("| ").Append(Cell(name))
              .Append(" | ").Append(Cell(version))
              .Append(" | ").Append(Cell(provider))
              .Append(" | ").Append(Cell(date))
              .Append(" |\n");
            rendered++;
        }
        if (drivers.Count > rendered)
        {
            sb.Append("\n… ещё ").Append((drivers.Count - rendered).ToString(Inv)).Append(" (показаны первые ")
              .Append(rendered.ToString(Inv)).Append(")\n");
        }
        sb.Append('\n');
    }

    private static List<string> SplitList(string? value)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(value)) return list;
        foreach (var chunk in value.Replace("\r\n", "\n").Split(new[] { '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = chunk.Trim();
            if (t.Length > 0) list.Add(t);
        }
        return list;
    }

    private static List<string> SplitParts(string entry)
    {
        var list = new List<string>();
        foreach (var p in (entry ?? "").Split('|'))
            list.Add(p.Trim());
        return list;
    }

    private static void AppendSmart(StringBuilder sb, ReportData data)
    {
        sb.Append("## SMART\n\n");

        var list = data.Smart;
        if (list == null || list.Count == 0)
        {
            sb.Append("Нет данных.\n\n");
            return;
        }

        sb.Append("| Модель | Тип | Объём ГБ | Здоровье | Часы | Износ % | Ошибки чт. | Ошибки зап. | Темп. °C |\n");
        sb.Append("|---|---|---:|---|---:|---:|---:|---:|---:|\n");

        int rendered = 0;
        foreach (var disk in list)
        {
            if (disk == null) continue;
            sb.Append("| ").Append(Cell(disk.Model))
              .Append(" | ").Append(Cell(disk.MediaType))
              .Append(" | ").Append(disk.SizeGb.ToString(Inv))
              .Append(" | ").Append(Cell(string.IsNullOrWhiteSpace(disk.Health) ? "—" : disk.Health))
              .Append(" | ").Append(disk.PowerOnHours.ToString(Inv))
              .Append(" | ").Append(disk.Wear.ToString(Inv))
              .Append(" | ").Append(disk.ReadErrors.ToString(Inv))
              .Append(" | ").Append(disk.WriteErrors.ToString(Inv))
              .Append(" | ").Append(disk.TemperatureC > 0 ? disk.TemperatureC.ToString(Inv) : "—")
              .Append(" |\n");
            rendered++;
        }

        if (rendered == 0) sb.Append("\nНет данных.\n");
        sb.Append('\n');
    }

    private static void AppendEvents(StringBuilder sb, ReportData data)
    {
        var ev = data.Events ?? new EventSummary();
        sb.Append("## Журнал событий (").Append(EventsDays.ToString(Inv)).Append(" дней)\n\n");

        sb.Append("- Ошибок: ").Append(ev.TotalErrors.ToString(Inv))
          .Append("; предупреждений: ").Append(ev.TotalWarnings.ToString(Inv)).Append(';')
          .Append(" WHEA: ").Append(ev.WheaErrors.ToString(Inv)).Append('\n');

        var providers = new List<string>();
        if (ev.TopProviders != null)
        {
            foreach (var p in ev.TopProviders)
            {
                if (!string.IsNullOrWhiteSpace(p)) providers.Add(Esc(p!.Trim()));
            }
        }
        sb.Append("- Топ провайдеров: ").Append(providers.Count > 0 ? string.Join(", ", providers) : "нет").Append("\n\n");

        sb.Append("### Группы событий\n\n");
        var groups = new List<EventGroup>();
        if (ev.Groups != null)
        {
            foreach (var g in ev.Groups)
            {
                if (g != null) groups.Add(g);
            }
        }
        if (groups.Count > 0)
        {
            sb.Append("| Источник | Кол-во | Пояснение | Пример |\n");
            sb.Append("|---|---|---|---|\n");
            foreach (var g in groups)
            {
                sb.Append("| ").Append(Cell(g.Provider))
                  .Append(" | ").Append(g.Count.ToString(Inv))
                  .Append(" | ").Append(Cell(g.Explanation))
                  .Append(" | ").Append(Esc(Truncate(g.Sample, MaxMessageChars)))
                  .Append(" |\n");
            }
            sb.Append('\n');
        }
        else
        {
            sb.Append("Групп событий нет.\n\n");
        }

        var items = new List<EventItem>();
        if (ev.Items != null)
        {
            foreach (var item in ev.Items)
            {
                if (item != null) items.Add(item);
            }
        }

        if (items.Count == 0)
        {
            sb.Append("Событий нет.\n\n");
            return;
        }

        int start = Math.Max(0, items.Count - MaxEventRows);
        sb.Append("| Время | Провайдер | Уровень | Сообщение |\n");
        sb.Append("|---|---|---|---|\n");
        for (int i = start; i < items.Count; i++)
        {
            var item = items[i];
            string time;
            try { time = item.Time.ToString("yyyy-MM-dd HH:mm:ss", Inv); }
            catch { time = ""; }

            sb.Append("| ").Append(Esc(time))
              .Append(" | ").Append(Cell(item.Provider))
              .Append(" | ").Append(Esc(LevelLabel(item.Level)))
              .Append(" | ").Append(Esc(Truncate(item.Message, MaxMessageChars)))
              .Append(" |\n");
        }

        sb.Append('\n');
    }

    private static void AppendStress(StringBuilder sb, ReportData data)
    {
        sb.Append("## Стресс-тесты\n\n");

        var views = ReadStressList(data.Stress);
        if (views.Count == 0)
        {
            sb.Append("Стресс-тесты не запускались.\n\n");
            return;
        }

        foreach (var v in views)
        {
            string label = v.KindLabel.Length > 0 ? v.KindLabel : "Стресс-тест";
            sb.Append("### ").Append(Esc(label))
              .Append(" (").Append(FormatDuration(v.Duration)).Append(") — ")
              .Append(Esc(Truncate(v.Summary, 300))).Append("\n\n");

            bool hasTemp = v.MaxTempC > 0 || v.AvgTempC > 0 || v.MinTempC > 0;
            if (hasTemp)
            {
                sb.Append("- Температура: ").Append(FormatNumber(v.MinTempC))
                  .Append(" / ").Append(FormatNumber(v.AvgTempC))
                  .Append(" / ").Append(FormatNumber(v.MaxTempC))
                  .Append(" °C (лимит: не указан)\n");
            }
            else
            {
                sb.Append("- Температура: температура недоступна\n");
            }

            sb.Append("- Загрузка CPU avg: ").Append(FormatNumber(v.AvgCpuLoadPct)).Append(" %\n");
            sb.Append("- Частота CPU avg: ").Append(FormatNumber(v.AvgCpuClockMhz)).Append(" MHz");

            var clocks = new List<double>();
            foreach (var s in v.Samples)
            {
                if (s.CpuClockMhz > 0) clocks.Add(s.CpuClockMhz);
            }
            if (clocks.Count > 0)
            {
                sb.Append(" (min/max: ").Append(FormatNumber(Min(clocks))).Append('/').Append(FormatNumber(Max(clocks))).Append(")");
            }
            sb.Append('\n');

            string throughput;
            if (v.ThroughputAvg == 0 && string.IsNullOrWhiteSpace(v.ThroughputUnit))
            {
                throughput = "н/д";
            }
            else
            {
                throughput = (FormatNumber(v.ThroughputAvg) + (string.IsNullOrWhiteSpace(v.ThroughputUnit) ? "" : " " + v.ThroughputUnit.Trim())).Trim();
            }
            sb.Append("- Пропускная способность: ").Append(throughput).Append('\n');

            sb.Append("- Ошибок: ").Append(v.Errors.ToString(Inv))
              .Append("; остановлен по температуре: ").Append(v.StoppedByTemperature ? "да" : "нет")
              .Append("; сэмплов: ").Append(v.Samples.Count.ToString(Inv)).Append('\n');

            if (v.Samples.Count > 0)
            {
                int stride = v.Samples.Count <= MaxSeriesPoints
                    ? 1
                    : (int)Math.Ceiling(v.Samples.Count / (double)MaxSeriesPoints);

                bool gpuKind = IsGpuKind(v.KindRaw);
                var points = new List<string>();
                for (int i = 0; i < v.Samples.Count && points.Count < MaxSeriesPoints; i += stride)
                {
                    var s = v.Samples[i];
                    string p = "t=" + s.Seconds.ToString("0.0", Inv) + "s " +
                               s.CpuTempC.ToString("0.0", Inv) + "°C " +
                               s.CpuLoadPct.ToString("0", Inv) + "% " +
                               s.CpuClockMhz.ToString("0", Inv) + "MHz";
                    if (gpuKind)
                    {
                        p += " gpu=" + s.GpuLoadPct.ToString("0", Inv) + "% " +
                             s.GpuTempC.ToString("0.0", Inv) + "°C";
                    }
                    points.Add(p);
                }

                sb.Append("- Метрики по времени (каждые ").Append(stride.ToString(Inv))
                  .Append("-й сэмпл, до ").Append(MaxSeriesPoints.ToString(Inv)).Append(" точек): ")
                  .Append(string.Join("; ", points)).Append('\n');
            }

            sb.Append('\n');
        }
    }

    private static void AppendBenchmarks(StringBuilder sb, ReportData data)
    {
        sb.Append("## Бенчмарки\n\n");

        var views = ReadBenchmarkList(data.Benchmarks);
        if (views.Count == 0)
        {
            sb.Append("Бенчмарки не запускались.\n\n");
            return;
        }

        sb.Append("| Тест | Результат | Ед. | Детали |\n");
        sb.Append("|---|---:|---|---|\n");
        foreach (var b in views)
        {
            sb.Append("| ").Append(Cell(b.Name))
              .Append(" | ").Append(FormatNumber(b.Score))
              .Append(" | ").Append(Cell(b.Unit))
              .Append(" | ").Append(Cell(b.Details))
              .Append(" |\n");
        }
        sb.Append('\n');
    }

    private static void AppendVerdictDetails(StringBuilder sb, ReportData data)
    {
        var list = data.VerdictDetails;
        if (list is null || list.Count == 0) return;
        sb.Append("## Вердикт\n\n");
        sb.Append("| Область | Статус | Что | Детали |\n|---|---|---|---|\n");
        foreach (var v in list)
        {
            if (v is null) continue;
            sb.Append("| ").Append(Cell(v.Area)).Append(" | ").Append(Cell(v.Status)).Append(" | ")
              .Append(Cell(v.Title)).Append(" | ").Append(Cell(v.Detail)).Append(" |\n");
        }
        sb.Append("\n");
    }

    private static void AppendSensorsMd(StringBuilder sb, ReportData data)
    {
        var list = data.Sensors;
        if (list is null || list.Count == 0) return;
        sb.Append("## Датчики\n\n");
        sb.Append("| Устройство | Датчик | Значение | Ед. |\n|---|---|---|---|\n");
        int n = 0;
        foreach (var s in list)
        {
            if (s is null) continue;
            sb.Append("| ").Append(Cell(s.Hardware)).Append(" | ").Append(Cell(s.Name)).Append(" | ")
              .Append(s.Value.ToString("0.##", Inv)).Append(" | ").Append(Cell(s.Unit)).Append(" |\n");
            if (++n >= 150) break;
        }
        sb.Append("\n");
    }

    private static void AppendUnavailable(StringBuilder sb, ReportData data)
    {
        sb.Append("## Недоступные данные\n\n");
        sb.Append("- Температура CPU, частота, мощность и SMART-износ (часы/ошибки) могут требовать прав администратора.\n");

        var smart = data.Smart;
        if (smart == null || smart.Count == 0 || !HasAnySmart(smart))
        {
            sb.Append("- SMART: нет данных (нужны права администратора или накопитель не отдаёт Reliability Counters).\n");
        }

        foreach (var v in ReadStressList(data.Stress))
        {
            if (v.MaxTempC == 0 && v.AvgTempC == 0 && v.MinTempC == 0)
            {
                sb.Append("- Стресс-тест ").Append(Esc(v.KindLabel.Length > 0 ? v.KindLabel : "стресс"))
                  .Append(": температура недоступна.\n");
            }
        }

        if (data.Benchmarks == null || data.Benchmarks.Count == 0)
        {
            sb.Append("- Бенчмарки не запускались — данных о производительности нет.\n");
        }

        sb.Append('\n');
    }

    private static void AppendFooter(StringBuilder sb)
    {
        sb.Append("_Отчёт сформирован AIO-ST v").Append(AppVersion).Append(" (All-in-One Stress Test)._");
        sb.Append('\n');
    }

    private static string MinimalMarkdown()
    {
        return "# AIO-ST Diagnostic Report\n\n" +
               "<!-- ai-instructions -->\n" +
               "Ты — опытный инженер-диагност ПК. Ниже отчёт AIO-ST (железо, SMART, журнал событий, стресс-тесты, бенчмарки). " +
               "Проанализируй и ответь по-русски: 1) признаки неисправности (перегрев, троттлинг, ошибки тестов, деградация диска, нестабильность питания/сети) с цифрами; " +
               "2) насколько данным можно верить (чего не хватает); 3) что проверить/сделать дальше. Не выдумывай отсутствующих данных.\n" +
               "<!-- /ai-instructions -->\n\n" +
               "## Система\n\nНет данных.\n\n" +
               "## SMART\n\nНет данных.\n\n" +
               "## Устройства\n\nНет данных.\n\n" +
               "## Драйверы\n\nНет данных.\n\n" +
               "## Журнал событий (7 дней)\n\nНет данных.\n\n" +
               "## Стресс-тесты\n\nНет данных.\n\n" +
               "## Бенчмарки\n\nНет данных.\n\n" +
               "## Недоступные данные\n\n- Отчёт сформирован с ошибкой.\n\n" +
               "_Отчёт сформирован AIO-ST v" + AppVersion + " (All-in-One Stress Test)._\n";
    }

    // ------------------------------------------------------------------ views (reflection over Stress types)

    private sealed class SampleView
    {
        public double Seconds, CpuLoadPct, CpuTempC, CpuClockMhz, CpuPowerW;
        public double GpuLoadPct, GpuTempC, RamUsedPct, ThroughputMbps;
    }

    private sealed class StressView
    {
        public string KindRaw = "";
        public string KindLabel = "";
        public TimeSpan Duration;
        public int Errors;
        public double MinTempC, MaxTempC, AvgTempC;
        public double AvgCpuLoadPct, AvgCpuClockMhz;
        public double ThroughputAvg;
        public string ThroughputUnit = "";
        public bool StoppedByTemperature;
        public string Summary = "";
        public List<SampleView> Samples = new();
    }

    private sealed class BenchmarkView
    {
        public string Name = "";
        public double Score;
        public string Unit = "";
        public string Details = "";
    }

    private static List<StressView> ReadStressList(List<object>? list)
    {
        var result = new List<StressView>();
        if (list == null) return result;
        foreach (var item in list)
        {
            if (item == null) continue;
            try { result.Add(ReadStress(item)); }
            catch (Exception ex) { Warn("stress item", ex); }
        }
        return result;
    }

    private static StressView ReadStress(object item)
    {
        var v = new StressView();
        if (item is string text)
        {
            v.KindRaw = "";
            v.KindLabel = "Стресс-тест";
            v.Summary = text;
            return v;
        }

        object? kindObj = GetMember(item, "Kind", "KindName", "Name");
        v.KindRaw = FormatEnumOrString(kindObj);
        v.KindLabel = KindLabel(v.KindRaw);

        object? dur = GetMember(item, "Duration");
        v.Duration = dur is TimeSpan ts ? ts : TimeSpan.Zero;
        v.Errors = (int)ToDouble(GetMember(item, "Errors"));
        v.MinTempC = ToDouble(GetMember(item, "MinTempC"));
        v.MaxTempC = ToDouble(GetMember(item, "MaxTempC"));
        v.AvgTempC = ToDouble(GetMember(item, "AvgTempC"));
        v.AvgCpuLoadPct = ToDouble(GetMember(item, "AvgCpuLoadPct"));
        v.AvgCpuClockMhz = ToDouble(GetMember(item, "AvgCpuClockMhz"));
        v.ThroughputAvg = ToDouble(GetMember(item, "ThroughputAvg"));
        v.ThroughputUnit = FormatValue(GetMember(item, "ThroughputUnit"));
        v.StoppedByTemperature = ToBool(GetMember(item, "StoppedByTemperature"));
        v.Summary = FormatValue(GetMember(item, "Summary"));

        object? samples = GetMember(item, "Samples");
        if (samples is IEnumerable en && samples is not string)
        {
            foreach (var s in en)
            {
                if (s == null) continue;
                try { v.Samples.Add(ReadSample(s)); }
                catch (Exception ex) { Warn("sample", ex); }
            }
        }

        if (v.Duration == TimeSpan.Zero && v.Samples.Count > 0)
        {
            v.Duration = TimeSpan.FromSeconds(v.Samples[v.Samples.Count - 1].Seconds);
        }

        return v;
    }

    private static SampleView ReadSample(object s)
    {
        return new SampleView
        {
            Seconds = ToDouble(GetMember(s, "Seconds")),
            CpuLoadPct = ToDouble(GetMember(s, "CpuLoadPct")),
            CpuTempC = ToDouble(GetMember(s, "CpuTempC")),
            CpuClockMhz = ToDouble(GetMember(s, "CpuClockMhz")),
            CpuPowerW = ToDouble(GetMember(s, "CpuPowerW")),
            GpuLoadPct = ToDouble(GetMember(s, "GpuLoadPct")),
            GpuTempC = ToDouble(GetMember(s, "GpuTempC")),
            RamUsedPct = ToDouble(GetMember(s, "RamUsedPct")),
            ThroughputMbps = ToDouble(GetMember(s, "ThroughputMbps")),
        };
    }

    private static List<BenchmarkView> ReadBenchmarkList(List<object>? list)
    {
        var result = new List<BenchmarkView>();
        if (list == null) return result;
        foreach (var item in list)
        {
            if (item == null) continue;
            try
            {
                if (item is string text)
                {
                    result.Add(new BenchmarkView { Name = text });
                    continue;
                }

                result.Add(new BenchmarkView
                {
                    Name = FormatValue(GetMember(item, "Name")),
                    Score = ToDouble(GetMember(item, "Score")),
                    Unit = FormatValue(GetMember(item, "Unit")),
                    Details = FormatValue(GetMember(item, "Details")),
                });
            }
            catch (Exception ex) { Warn("benchmark item", ex); }
        }
        return result;
    }

    private static bool HasAnySmart(List<SmartInfo> list)
    {
        foreach (var d in list)
        {
            if (d != null && (!string.IsNullOrWhiteSpace(d.Model) || !string.IsNullOrWhiteSpace(d.Health) || d.SizeGb > 0))
            {
                return true;
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ formatting / escaping

    private static string KindLabel(string raw)
    {
        switch ((raw ?? "").Trim().ToLowerInvariant())
        {
            case "cpu": return "CPU";
            case "cpuram": return "CPU+RAM";
            case "memory": return "Память";
            case "gpu": return "GPU";
            case "vram": return "VRAM";
            case "disk": return "Диск";
            case "power": return "Питание";
            case "network": return "Сеть";
            case "": return "";
            default: return raw!.Trim();
        }
    }

    private static bool IsGpuKind(string raw)
    {
        string k = (raw ?? "").Trim().ToLowerInvariant();
        return k == "gpu" || k == "vram";
    }

    private static string LevelLabel(int level)
    {
        return level switch
        {
            1 => "Ошибка",
            2 => "Критическая",
            3 => "Предупреждение",
            _ => level.ToString(Inv),
        };
    }

    private static void MdRow(StringBuilder sb, string label, string? value)
    {
        string v = (value ?? "").Trim();
        if (v.Length == 0) v = "—";
        sb.Append("| ").Append(Esc(label)).Append(" | ").Append(Cell(v)).Append(" |\n");
    }

    private static string Cell(string? s)
    {
        return Esc((s ?? "").Trim());
    }

    /// <summary>Escapes a Markdown table cell: pipes become \| and line breaks become spaces.</summary>
    private static string Esc(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        string t = s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        return t.Replace("|", "\\|");
    }

    private static string Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        string t = s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (t.Length <= max) return t;
        return t.Substring(0, Math.Max(0, max - 1)) + "…";
    }

    private static string JoinNonEmpty(string sep, params string?[] parts)
    {
        var list = new List<string>();
        foreach (var p in parts)
        {
            if (!string.IsNullOrWhiteSpace(p)) list.Add(p!.Trim());
        }
        return string.Join(sep, list);
    }

    private static string FormatNumber(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "0";
        return Math.Round(v, 2).ToString("0.##", Inv);
    }

    private static double Min(List<double> values)
    {
        double m = values[0];
        for (int i = 1; i < values.Count; i++) if (values[i] < m) m = values[i];
        return m;
    }

    private static double Max(List<double> values)
    {
        double m = values[0];
        for (int i = 1; i < values.Count; i++) if (values[i] > m) m = values[i];
        return m;
    }

    private static string FormatDuration(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        if (ts.TotalHours >= 1)
            return ((int)ts.TotalHours).ToString(Inv) + "h " + ts.Minutes.ToString("00", Inv) + "m " + ts.Seconds.ToString("00", Inv) + "s";
        if (ts.TotalMinutes >= 1)
            return ts.Minutes.ToString(Inv) + "m " + ts.Seconds.ToString("00", Inv) + "s";
        return ts.TotalSeconds.ToString("0.#", Inv) + "s";
    }

    private static string FormatValue(object? v)
    {
        if (v == null) return "";
        try
        {
            if (v is string s) return s;
            if (v is bool b) return b ? "true" : "false";
            if (v is TimeSpan ts) return FormatDuration(ts);
            if (v is double d) return FormatNumber(d);
            if (v is float f) return FormatNumber(f);
            if (v is decimal m) return FormatNumber((double)m);
            if (v is Enum) return v.ToString() ?? "";
            return Convert.ToString(v, Inv) ?? "";
        }
        catch { return ""; }
    }

    private static string FormatEnumOrString(object? v)
    {
        if (v == null) return "";
        if (v is Enum) return v.ToString() ?? "";
        return (FormatValue(v)).Trim();
    }

    // ------------------------------------------------------------------ reflection helpers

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
                    var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (p != null && p.CanRead && p.GetIndexParameters().Length == 0)
                    {
                        return p.GetValue(obj);
                    }
                }
                catch { }

                try
                {
                    var f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (f != null) return f.GetValue(obj);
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
        catch { return 0; }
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
        catch { return false; }
    }

    private static void Warn(string where, Exception ex)
    {
        try { System.Diagnostics.Debug.WriteLine("[AIO-ST] AiReportBuilder " + where + ": " + ex.Message); }
        catch { }
    }
}
