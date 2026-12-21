using System.Linq;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress.Models;

namespace AIO.St.Stress;

/// <summary>
/// Builds the "Здоровье" (health) verdict from hardware, SMART, event log,
/// stress results and live sensor readings. Never throws: every area is
/// evaluated inside its own guard and missing data yields Unknown/"нет данных".
/// </summary>
public sealed class VerdictService : IVerdictService
{
    public const string AreaSmart = "SMART";
    public const string AreaStress = "Стресс-тесты";
    public const string AreaSensors = "Датчики";
    public const string AreaEvents = "Журнал событий";
    public const string AreaDevices = "Устройства";
    public const string AreaBattery = "Батарея";
    public const string NoData = "нет данных";

    public List<VerdictItem> Evaluate(
        HardwareInfo hw,
        List<SmartInfo> smart,
        EventSummary events,
        IReadOnlyList<StressResult>? stress,
        IReadOnlyList<BenchmarkResult>? benchmarks,
        IReadOnlyList<SensorItem>? sensors)
    {
        var items = new List<VerdictItem>();

        try { EvaluateSmart(smart, items); } catch { items.Add(Make(AreaSmart, VerdictStatus.Unknown, "Ошибка оценки", "не удалось оценить SMART")); }
        try { EvaluateStress(stress, sensors, items); } catch { items.Add(Make(AreaStress, VerdictStatus.Unknown, "Ошибка оценки", "не удалось оценить стресс-тесты")); }
        try { EvaluateSensors(sensors, items); } catch { items.Add(Make(AreaSensors, VerdictStatus.Unknown, "Ошибка оценки", "не удалось оценить датчики")); }
        try { EvaluateEvents(events, items); } catch { items.Add(Make(AreaEvents, VerdictStatus.Unknown, "Ошибка оценки", "не удалось оценить журнал")); }
        try { EvaluateDevices(hw, items); } catch { items.Add(Make(AreaDevices, VerdictStatus.Unknown, "Ошибка оценки", "не удалось оценить устройства")); }
        try { EvaluateBattery(hw, items); } catch { items.Add(Make(AreaBattery, VerdictStatus.Unknown, "Ошибка оценки", "не удалось оценить батарею")); }

        return items;
    }

    // ---------------------------------------------------------------- overall

    /// <summary>Critical &gt; Warning &gt; Ok; Unknown only when nothing else is known.</summary>
    public static VerdictStatus Aggregate(IEnumerable<VerdictItem>? items)
    {
        if (items is null) return VerdictStatus.Unknown;
        bool anyCritical = false, anyWarning = false, anyOk = false, anyUnknown = false;
        foreach (var i in items)
        {
            switch (i.Status)
            {
                case VerdictStatus.Critical: anyCritical = true; break;
                case VerdictStatus.Warning: anyWarning = true; break;
                case VerdictStatus.Ok: anyOk = true; break;
                default: anyUnknown = true; break;
            }
        }
        if (anyCritical) return VerdictStatus.Critical;
        if (anyWarning) return VerdictStatus.Warning;
        if (anyOk) return VerdictStatus.Ok;
        return anyUnknown ? VerdictStatus.Unknown : VerdictStatus.Unknown;
    }

    public static string OverallTitle(VerdictStatus status) => status switch
    {
        VerdictStatus.Critical => "Критические проблемы",
        VerdictStatus.Warning => "Есть замечания",
        VerdictStatus.Ok => "Всё в норме",
        _ => "Нет данных"
    };

    // ---------------------------------------------------------------- SMART

    private static void EvaluateSmart(List<SmartInfo>? smart, List<VerdictItem> items)
    {
        if (smart is null || smart.Count == 0)
        {
            items.Add(Make(AreaSmart, VerdictStatus.Unknown, "Нет данных", NoData));
            return;
        }

        foreach (var d in smart)
        {
            if (d is null) continue;
            var model = string.IsNullOrWhiteSpace(d.Model) ? "Диск" : d.Model.Trim();
            var issues = new List<string>();
            var status = VerdictStatus.Ok;

            if (!string.Equals(d.Health, "OK", StringComparison.OrdinalIgnoreCase))
            {
                status = Worse(status, VerdictStatus.Critical);
                issues.Add($"состояние: {d.Health}");
            }
            if (d.Wear >= 80)
            {
                status = Worse(status, VerdictStatus.Warning);
                issues.Add($"износ {d.Wear}%");
            }
            if (d.ReadErrors + d.WriteErrors > 0)
            {
                status = Worse(status, VerdictStatus.Warning);
                issues.Add($"ошибки чт./зап.: {d.ReadErrors}/{d.WriteErrors}");
            }
            if (d.TemperatureC >= 60)
            {
                status = Worse(status, VerdictStatus.Warning);
                issues.Add($"температура {d.TemperatureC} °C");
            }

            bool countersZero = d.CountersUnavailable;
            if (countersZero)
            {
                if (status == VerdictStatus.Ok)
                {
                    status = VerdictStatus.Unknown;
                    items.Add(Make(AreaSmart, status, model, "счётчики SMART недоступны — нужны права администратора"));
                    continue;
                }
                issues.Add("счётчики SMART недоступны");
            }

            if (status == VerdictStatus.Ok)
            {
                // Missing counters are reported as "—" instead of the -1/0 sentinels:
                // Kingston NVMe omits PowerOnHours (-1), Samsung SATA omits temperature (0).
                var hours = d.PowerOnHours > 0 ? $"{d.PowerOnHours} ч" : "— ч";
                var temp = d.TemperatureC > 0 ? $"{d.TemperatureC} °C" : "— °C";
                items.Add(Make(AreaSmart, status, model,
                    $"OK: состояние OK, износ {d.Wear}%, {hours}, {temp}"));
            }
            else
            {
                var title = status == VerdictStatus.Critical ? "Критическое состояние" : "Есть замечания";
                items.Add(Make(AreaSmart, status, $"{model} — {title}", string.Join("; ", issues)));
            }
        }
    }

    // ---------------------------------------------------------------- Stress

    private static void EvaluateStress(IReadOnlyList<StressResult>? stress, IReadOnlyList<SensorItem>? sensors, List<VerdictItem> items)
    {
        if (stress is null || stress.Count == 0)
        {
            items.Add(Make(AreaStress, VerdictStatus.Unknown, "Нет данных", NoData));
            return;
        }

        foreach (var r in stress)
        {
            if (r is null) continue;
            var label = KindLabel(r.Kind);
            var issues = new List<string>();
            var status = VerdictStatus.Ok;

            if (r.Errors > 0)
            {
                status = Worse(status, VerdictStatus.Critical);
                issues.Add($"ошибок: {r.Errors}");
            }
            if (r.StoppedByTemperature)
            {
                status = Worse(status, VerdictStatus.Critical);
                issues.Add("остановлен по температуре");
            }

            double maxClock = 0;
            if (r.Samples is not null)
            {
                foreach (var s in r.Samples)
                    if (s is not null && s.CpuClockMhz > maxClock) maxClock = s.CpuClockMhz;
            }
            if (maxClock <= 0 && sensors is not null)
            {
                foreach (var s in sensors)
                    if (s is not null && s.Kind == SensorKind.Clock && s.Value > maxClock) maxClock = s.Value;
            }

            if (r.AvgCpuClockMhz > 0 && maxClock > 0 && r.AvgCpuClockMhz < 0.7 * maxClock)
            {
                status = Worse(status, VerdictStatus.Warning);
                issues.Add($"троттлинг: средняя частота {r.AvgCpuClockMhz:0} МГц < 70% от {maxClock:0} МГц");
            }

            if (status == VerdictStatus.Ok)
            {
                items.Add(Make(AreaStress, status, label, "OK: ошибок нет" + (r.AvgCpuClockMhz > 0 ? $", средняя частота {r.AvgCpuClockMhz:0} МГц" : "")));
            }
            else
            {
                var title = status == VerdictStatus.Critical ? $"{label} — критическая проблема" : $"{label} — замечание";
                items.Add(Make(AreaStress, status, title, string.Join("; ", issues)));
            }
        }
    }

    private static string KindLabel(StressKind kind) => kind switch
    {
        StressKind.Cpu => "CPU",
        StressKind.CpuRam => "CPU + RAM",
        StressKind.Memory => "Память",
        StressKind.Gpu => "GPU",
        StressKind.Disk => "Диск",
        StressKind.Power => "Питание",
        StressKind.Network => "Сеть",
        StressKind.Vram => "VRAM",
        _ => kind.ToString()
    };

    // ---------------------------------------------------------------- Sensors

    private static void EvaluateSensors(IReadOnlyList<SensorItem>? sensors, List<VerdictItem> items)
    {
        if (sensors is null || sensors.Count == 0)
        {
            items.Add(Make(AreaSensors, VerdictStatus.Unknown, "Нет данных", NoData));
            return;
        }

        int issueCount = 0;

        foreach (var s in sensors)
        {
            if (s is null) continue;

            if (s.Kind == SensorKind.Voltage)
            {
                var name = s.Name ?? "";
                if (name.IndexOf("+12V", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (s.Value < 11.0 || s.Value > 13.0)
                    {
                        issueCount++;
                        items.Add(Make(AreaSensors, VerdictStatus.Critical, name, $"напряжение {s.Value:0.00} В — вне допустимого диапазона 11.0–13.0 В"));
                    }
                    else if (s.Value < 11.4 || s.Value > 12.6)
                    {
                        issueCount++;
                        items.Add(Make(AreaSensors, VerdictStatus.Warning, name, $"напряжение {s.Value:0.00} В — вне нормы 11.4–12.6 В"));
                    }
                }
                else if (name.IndexOf("+5V", StringComparison.OrdinalIgnoreCase) >= 0 &&
                         name.IndexOf("VSB", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    if (s.Value < 4.75 || s.Value > 5.25)
                    {
                        issueCount++;
                        items.Add(Make(AreaSensors, VerdictStatus.Warning, name, $"напряжение {s.Value:0.00} В — вне нормы 4.75–5.25 В"));
                    }
                }
                else if (name.IndexOf("+3.3V", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (s.Value < 3.14 || s.Value > 3.46)
                    {
                        issueCount++;
                        items.Add(Make(AreaSensors, VerdictStatus.Warning, name, $"напряжение {s.Value:0.00} В — вне нормы 3.14–3.46 В"));
                    }
                }
            }
        }

        // GPU temperature >= 85 C
        foreach (var s in sensors)
        {
            if (s is null || s.Kind != SensorKind.Temperature) continue;
            bool isGpu = SensorClassifier.IsGpu(s);
            if (isGpu && s.Value >= 85)
            {
                issueCount++;
                items.Add(Make(AreaSensors, VerdictStatus.Warning, s.Name, $"температура GPU {s.Value:0} °C (порог 85 °C)"));
            }
        }

        // Fan at 0 RPM while the CPU/GPU is hot. Many boards have unconnected channels
        // (MSI "Pump Fan", Nuvoton "Fan #N") that always read 0 - warn only when no fan is
        // spinning at all, or when the CPU fan is stopped and no pump (AIO) is running.
        var zeroFans = new List<string>();
        bool anyFanSpinning = false, cpuFanZero = false, pumpSpinning = false;
        foreach (var s in sensors)
        {
            if (s is null || s.Kind != SensorKind.Fan) continue;
            var nm = (s.Name ?? string.Empty).Trim();
            if (nm.Length == 0) nm = "Вентилятор";
            bool isPump = nm.IndexOf("Pump", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isCpu = nm.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) >= 0;
            if (s.Value > 0)
            {
                anyFanSpinning = true;
                if (isPump) pumpSpinning = true;
            }
            else
            {
                zeroFans.Add(nm);
                if (isCpu) cpuFanZero = true;
            }
        }
        string? warnFan = null;
        if (zeroFans.Count > 0 && !anyFanSpinning) warnFan = zeroFans[0];
        else if (cpuFanZero && !pumpSpinning)
            warnFan = zeroFans.FirstOrDefault(n => n.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) >= 0);
        if (warnFan != null)
        {
            string fanName = warnFan;
            double maxTemp = 0;
            foreach (var s in sensors)
            {
                if (s is null || s.Kind != SensorKind.Temperature) continue;
                var nm = s.Name ?? string.Empty;
                if (nm.Contains("Distance", StringComparison.OrdinalIgnoreCase)
                    || nm.Contains("TjMax", StringComparison.OrdinalIgnoreCase)) continue; // headroom, not a temperature
                // Only CPU/GPU temperatures are meaningful for the fan check. Unconnected
                // motherboard channels (Nuvoton "Temperature #N") often read 100+ C garbage,
                // which produced a false "fan 0 RPM at 118 C" warning.
                if (!SensorClassifier.IsCpu(s) && !SensorClassifier.IsGpu(s)) continue;
                if (s.Value <= 0 || s.Value > 115) continue; // implausible value - ignore
                if (s.Value > maxTemp) maxTemp = s.Value;
            }
            if (maxTemp > 70)
            {
                issueCount++;
                items.Add(Make(AreaSensors, VerdictStatus.Warning, fanName, $"вентилятор 0 RPM при температуре {maxTemp:0} °C (порог 70 °C)"));
            }
        }

        // CPU temperature sensor missing (e.g. LHM cannot read it): the "OK" verdict above
        // would hide the problem, so say it explicitly with a hint how to fix it.
        bool hasCpuTemp = false;
        foreach (var s in sensors)
        {
            if (s is null || s.Kind != SensorKind.Temperature) continue;
            if (!SensorClassifier.IsCpu(s)) continue;
            if (s.Value > 0 && s.Value <= 115) { hasCpuTemp = true; break; }
        }
        if (!hasCpuTemp)
        {
            issueCount++;
            items.Add(Make(AreaSensors, VerdictStatus.Warning, "Датчик температуры CPU",
                "не найден - проверьте права администратора, драйвер LHM (PawnIO/WinRing0) и датчики в разделе «Мониторинг»"));
        }

        if (issueCount == 0)
            items.Add(Make(AreaSensors, VerdictStatus.Ok, "Датчики", "OK: напряжения, температуры и вентиляторы в норме"));
    }

    // ---------------------------------------------------------------- Events

    private static void EvaluateEvents(EventSummary? events, List<VerdictItem> items)
    {
        if (events is null)
        {
            items.Add(Make(AreaEvents, VerdictStatus.Unknown, "Нет данных", NoData));
            return;
        }

        string? whea = null;
        if (events.TopProviders is not null)
        {
            foreach (var p in events.TopProviders)
            {
                if (!string.IsNullOrEmpty(p) && p.IndexOf("WHEA", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    whea = p;
                    break;
                }
            }
        }

        if (whea is not null)
        {
            items.Add(Make(AreaEvents, VerdictStatus.Warning, "WHEA-Logger",
                $"ошибки оборудования WHEA: {whea} (ошибок: {events.TotalErrors}, предупреждений: {events.TotalWarnings})"));
        }
        else
        {
            items.Add(Make(AreaEvents, VerdictStatus.Ok, "OK",
                $"ошибок WHEA нет (ошибок: {events.TotalErrors}, предупреждений: {events.TotalWarnings})"));
        }
    }

    // ---------------------------------------------------------------- Devices

    private static void EvaluateDevices(HardwareInfo? hw, List<VerdictItem> items)
    {
        if (hw is null) return;
        string raw = (hw.ProblemDevices ?? "").Trim();
        if (raw.Length == 0) return;

        var entries = new List<string>();
        foreach (var chunk in raw.Replace("\r\n", "\n").Split(new[] { '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = chunk.Trim();
            if (t.Length > 0) entries.Add(t);
        }
        if (entries.Count == 0) return;

        var brief = new List<string>();
        foreach (var entry in entries)
        {
            if (brief.Count >= 3) break;
            var parts = new List<string>();
            foreach (var p in entry.Split('|')) parts.Add(p.Trim());
            string cls = parts.Count > 0 ? parts[0] : "";
            string name = parts.Count > 1 ? parts[1] : "";
            string code = parts.Count > 2 ? parts[2] : "";
            string label = cls.Length > 0 && name.Length > 0 ? cls + " — " + name
                         : cls.Length > 0 ? cls
                         : name;
            brief.Add(label.Length > 0 ? label + " (код " + code + ")" : entry);
        }

        string detail = string.Join("; ", brief);
        if (entries.Count > brief.Count) detail += $"; ещё {entries.Count - brief.Count}";
        items.Add(Make(AreaDevices, VerdictStatus.Warning, "Проблемные устройства", detail));
    }

    // ---------------------------------------------------------------- Battery

    private static void EvaluateBattery(HardwareInfo? hw, List<VerdictItem> items)
    {
        var battery = hw?.BatteryInfo;
        if (battery == null || !battery.Present) return;

        double? wear = battery.WearPct;
        if (!wear.HasValue)
        {
            items.Add(Make(AreaBattery, VerdictStatus.Unknown, "Батарея", "износ не определён: нет данных о ёмкости"));
            return;
        }

        if (wear.Value > 50)
        {
            items.Add(Make(AreaBattery, VerdictStatus.Warning, "Батарея — большой износ",
                $"износ {wear.Value:0.#}% (остаточная ёмкость {battery.HealthPct:0.#}%)"));
        }
        else
        {
            items.Add(Make(AreaBattery, VerdictStatus.Ok, "Батарея", $"OK: износ {wear.Value:0.#}%"));
        }
    }

    // ---------------------------------------------------------------- helpers

    private static VerdictItem Make(string area, VerdictStatus status, string title, string detail) => new()
    {
        Area = area,
        Status = status,
        Title = title,
        Detail = detail
    };

    private static VerdictStatus Worse(VerdictStatus a, VerdictStatus b)
    {
        return Rank(b) > Rank(a) ? b : a;
    }

    private static int Rank(VerdictStatus s) => s switch
    {
        VerdictStatus.Critical => 3,
        VerdictStatus.Warning => 2,
        VerdictStatus.Unknown => 1,
        _ => 0
    };
}
