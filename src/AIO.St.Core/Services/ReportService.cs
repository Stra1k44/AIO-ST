using System.Collections;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

/// <summary>
/// Builds a self-contained HTML report: inline CSS, dark theme, no JavaScript,
/// no external resources. Every dynamic value is HTML-encoded.
/// </summary>
public sealed class ReportService : IReportService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private const string Css = @"
:root{
  --bg:#14171c; --card:#1d222b; --card2:#232a35; --border:#2a303b;
  --text:#e6e8ec; --muted:#9aa3b2; --accent:#4f8cff;
  --ok:#3ddc97; --warn:#ffb020; --err:#ff5c5c;
}
*{box-sizing:border-box}
html,body{margin:0;padding:0}
body{background:var(--bg);color:var(--text);font-family:'Segoe UI',system-ui,-apple-system,Roboto,Arial,sans-serif;font-size:14px;line-height:1.5}
.wrap{max-width:1100px;margin:0 auto;padding:28px 20px 60px}
.hero{display:flex;justify-content:space-between;align-items:flex-end;gap:16px;flex-wrap:wrap;padding:22px 24px;background:linear-gradient(135deg,#1d222b 0%,#171c24 100%);border:1px solid var(--border);border-radius:12px}
.logo{font-size:26px;font-weight:700;letter-spacing:.5px}
.logo span{color:var(--accent)}
.subtitle{color:var(--muted);font-size:13px;margin-top:2px}
.meta{text-align:right;color:var(--muted);font-size:12px}
.meta b{display:block;color:var(--text);font-size:14px;font-weight:600;margin-top:2px}
.toc{display:flex;gap:8px;flex-wrap:wrap;margin:18px 0 4px}
.toc a{color:var(--muted);text-decoration:none;border:1px solid var(--border);border-radius:999px;padding:4px 12px;font-size:12px}
.toc a:hover{color:var(--text);border-color:var(--accent)}
section.card{background:var(--card);border:1px solid var(--border);border-radius:12px;padding:20px 22px;margin-top:18px}
h2{margin:0 0 14px;font-size:16px;font-weight:600;letter-spacing:.3px;display:flex;align-items:center;gap:10px}
h2:before{content:'';width:4px;height:16px;border-radius:2px;background:var(--accent);display:inline-block}
h3{margin:16px 0 8px;font-size:13px;font-weight:600;color:var(--muted);text-transform:uppercase;letter-spacing:.6px}
table{width:100%;border-collapse:collapse;font-size:13px}
th{text-align:left;color:var(--muted);font-weight:600;font-size:11px;text-transform:uppercase;letter-spacing:.6px;padding:8px 10px;border-bottom:1px solid var(--border);white-space:nowrap}
td{padding:8px 10px;border-bottom:1px solid #232830;vertical-align:top}
tr:last-child td{border-bottom:none}
td.num,th.num{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}
table.kv td:first-child{color:var(--muted);width:210px;white-space:nowrap}
table.grid{width:100%;border-collapse:collapse;font-size:13px}
table.grid th{text-align:left;color:var(--muted);font-weight:600;padding:4px 8px;border-bottom:1px solid var(--border)}
table.grid td{padding:5px 8px;border-bottom:1px solid #2a303b;vertical-align:top}
.mono{font-family:Consolas,'Cascadia Mono',monospace;font-size:12px}
.muted{color:var(--muted)}
.chip{display:inline-block;background:var(--card2);border:1px solid var(--border);border-radius:999px;padding:3px 10px;margin:0 6px 6px 0;font-size:12px}
.badge{display:inline-block;border-radius:6px;padding:2px 8px;font-size:11px;font-weight:600;letter-spacing:.3px}
.b-ok{background:rgba(61,220,151,.14);color:var(--ok)}
.b-warn{background:rgba(255,176,32,.14);color:var(--warn)}
.b-err{background:rgba(255,92,92,.14);color:var(--err)}
.b-mut{background:var(--card2);color:var(--muted)}
.stats{display:flex;gap:12px;flex-wrap:wrap;margin:4px 0 14px}
.stat{background:var(--card2);border:1px solid var(--border);border-radius:10px;padding:10px 14px;min-width:120px}
.stat .v{font-size:20px;font-weight:600;font-variant-numeric:tabular-nums}
.stat .l{color:var(--muted);font-size:11px;text-transform:uppercase;letter-spacing:.5px}
.stress-item{background:var(--card2);border:1px solid var(--border);border-radius:10px;padding:14px 16px;margin-bottom:12px}
.stress-item .head{display:flex;justify-content:space-between;gap:12px;flex-wrap:wrap;margin-bottom:8px}
.stress-item .title{font-weight:600}
.stress-item table td{padding:5px 8px;border-bottom:1px solid #2a303b}
.stress-item table td:first-child{color:var(--muted);width:220px}
.verdict li{list-style:none;padding:8px 12px;margin-bottom:6px;background:var(--card2);border-left:3px solid var(--accent);border-radius:6px;font-size:13px}
.verdict{margin:0;padding:0}
.msg{max-width:560px;word-break:break-word}
footer{margin-top:26px;text-align:center;color:#5d6675;font-size:11px}
@media print{body{background:#14171c;-webkit-print-color-adjust:exact;print-color-adjust:exact}section.card{break-inside:avoid}}
";

    // ------------------------------------------------------------------ public API

    public string BuildHtml(ReportData data)
    {
        try
        {
            if (data == null) data = new ReportData();

            var sb = new StringBuilder(24 * 1024);
            sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n");
            sb.Append("<meta charset=\"utf-8\">\n");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
            sb.Append("<title>AIO-ST Report</title>\n");
            sb.Append("<style>").Append(Css).Append("</style>\n");
            sb.Append("</head>\n<body>\n<div class=\"wrap\">\n");

            AppendHero(sb, data);
            AppendToc(sb, data);
            AppendHardware(sb, data);
            AppendBattery(sb, data);
            AppendDevices(sb, data);
            AppendDrivers(sb, data);
            AppendSmart(sb, data);
            AppendEvents(sb, data);
            AppendSensors(sb, data);
            AppendStress(sb, data);
            AppendBenchmarks(sb, data);
            AppendVerdict(sb, data);

            sb.Append("<footer>AIO-ST \u2014 All-in-One Stress Test \u00B7 report generated locally \u00B7 no external resources</footer>\n");
            sb.Append("</div>\n</body>\n</html>\n");
            return sb.ToString();
        }
        catch (Exception ex)
        {
            Warn("BuildHtml", ex);
            return BuildFallbackHtml();
        }
    }

    public void SaveHtml(ReportData data, string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            string html = BuildHtml(data);
            string full;
            try { full = Path.GetFullPath(path); }
            catch { full = path; }

            try
            {
                var dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch { }

            File.WriteAllText(full, html, new UTF8Encoding(false));
        }
        catch (Exception ex) { Warn("SaveHtml", ex); }
    }

    private static string BuildFallbackHtml()
    {
        return "<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">" +
               "<title>AIO-ST Report</title>" +
               "<style>body{background:#14171c;color:#e6e8ec;font-family:'Segoe UI',Arial,sans-serif;padding:24px}</style>" +
               "</head><body><h1>AIO-ST Report</h1>" +
               "<section id=\"hardware\"><h2>Hardware</h2><p>No data.</p></section>" +
               "<section id=\"smart\"><h2>SMART</h2><p>No data.</p></section>" +
               "<section id=\"events\"><h2>Events</h2><p>No data.</p></section>" +
               "<section id=\"stress\"><h2>Stress</h2><p>No data.</p></section>" +
               "<section id=\"benchmarks\"><h2>Benchmarks</h2><p>No data.</p></section>" +
               "<section id=\"verdict\"><h2>Verdict</h2><p>No data.</p></section>" +
               "</body></html>\n";
    }

    // ------------------------------------------------------------------ sections

    private static void AppendHero(StringBuilder sb, ReportData data)
    {
        string generated;
        try { generated = data.Generated == default ? DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv) : data.Generated.ToString("yyyy-MM-dd HH:mm:ss", Inv); }
        catch { generated = ""; }

        sb.Append("<header class=\"hero\">\n");
        sb.Append("<div><div class=\"logo\">AIO<span>\u00B7</span>ST</div>");
        sb.Append("<div class=\"subtitle\">All-in-One Stress Test \u2014 system report</div></div>\n");
        sb.Append("<div class=\"meta\">Generated<b>").Append(E(generated)).Append("</b></div>\n");
        sb.Append("</header>\n");
    }

    private static void AppendToc(StringBuilder sb, ReportData data)
    {
        sb.Append("<nav class=\"toc\">");
        sb.Append("<a href=\"#hardware\">Hardware</a>");
        if (data?.Hardware?.BatteryInfo?.Present == true)
            sb.Append("<a href=\"#battery\">Батарея</a>");
        sb.Append("<a href=\"#devices\">Устройства (PnP)</a>");
        sb.Append("<a href=\"#drivers\">Драйверы</a>");
        sb.Append("<a href=\"#smart\">SMART</a>");
        sb.Append("<a href=\"#events\">Events</a>");
        sb.Append("<a href=\"#stress\">Stress</a>");
        sb.Append("<a href=\"#benchmarks\">Benchmarks</a>");
        sb.Append("<a href=\"#sensors\">Датчики</a>");
        sb.Append("<a href=\"#verdict\">Verdict</a>");
        sb.Append("</nav>\n");
    }

    private static void AppendHardware(StringBuilder sb, ReportData data)
    {
        var hw = data.Hardware ?? new HardwareInfo();

        sb.Append("<section class=\"card\" id=\"hardware\">\n<h2>Hardware</h2>\n<table class=\"kv\">\n");

        string board = JoinNonEmpty(" / ", hw.BoardManufacturer, hw.BoardProduct);
        string bios = JoinNonEmpty(" \u00B7 ", hw.BiosVersion, hw.BiosDate);
        string cpuSpecs = "";
        if (hw.CpuCores > 0 || hw.CpuThreads > 0)
            cpuSpecs = hw.CpuCores + " cores / " + (hw.CpuThreads > 0 ? hw.CpuThreads : hw.CpuCores) + " threads";
        string os = JoinNonEmpty(" \u00B7 build ", hw.OsCaption, hw.OsBuild);

        Row(sb, "Host name", hw.HostName);
        Row(sb, "Motherboard", board);
        Row(sb, "BIOS", bios);
        Row(sb, "CPU", hw.CpuName);
        Row(sb, "CPU cores / threads", cpuSpecs);
        Row(sb, "Memory total", hw.RamTotalGb > 0 ? FormatNumber(hw.RamTotalGb) + " GB" : "");
        Row(sb, "Memory modules", hw.RamModules);
        if (!string.IsNullOrWhiteSpace(hw.RamSummary))
            Row(sb, "Memory summary", hw.RamSummary);
        Row(sb, "Disks", hw.Disks);
        Row(sb, "Graphics", hw.Gpus);
        Row(sb, "Operating system", os);

        sb.Append("</table>\n");
        AppendRamModules(sb, hw);
        sb.Append("</section>\n");
    }

    private static void AppendRamModules(StringBuilder sb, HardwareInfo hw)
    {
        var list = hw.RamModuleList;
        if (list == null || list.Count == 0) return;

        sb.Append("<h3>Модули памяти</h3>\n");
        sb.Append("<table>\n<thead><tr>");
        sb.Append("<th>Слот</th><th>Банк</th><th class=\"num\">ГБ</th>");
        sb.Append("<th class=\"num\">Заявл., МГц</th><th class=\"num\">Рабочая, МГц</th>");
        sb.Append("<th>Тип</th><th>Производитель</th><th>PartNumber</th><th>Серийный №</th>");
        sb.Append("</tr></thead>\n<tbody>\n");

        foreach (var m in list)
        {
            if (m == null) continue;
            sb.Append("<tr>");
            sb.Append("<td>").Append(E(m.DeviceLocator)).Append("</td>");
            sb.Append("<td>").Append(E(string.IsNullOrWhiteSpace(m.BankLabel) ? "\u2014" : m.BankLabel)).Append("</td>");
            sb.Append("<td class=\"num\">").Append(E(m.CapacityGb > 0 ? FormatNumber(m.CapacityGb) : "\u2014")).Append("</td>");
            sb.Append("<td class=\"num\">").Append(E(m.Speed > 0 ? m.Speed.ToString(Inv) : "\u2014")).Append("</td>");
            sb.Append("<td class=\"num\">").Append(E(m.ConfiguredClockSpeed > 0 ? m.ConfiguredClockSpeed.ToString(Inv) : "\u2014")).Append("</td>");
            sb.Append("<td>").Append(E(string.IsNullOrWhiteSpace(m.MemoryType) ? "\u2014" : m.MemoryType)).Append("</td>");
            sb.Append("<td>").Append(E(string.IsNullOrWhiteSpace(m.Manufacturer) ? "\u2014" : m.Manufacturer)).Append("</td>");
            sb.Append("<td class=\"mono\">").Append(E(string.IsNullOrWhiteSpace(m.PartNumber) ? "\u2014" : m.PartNumber)).Append("</td>");
            sb.Append("<td class=\"mono\">").Append(E(string.IsNullOrWhiteSpace(m.SerialNumber) ? "\u2014" : m.SerialNumber)).Append("</td>");
            sb.Append("</tr>\n");
        }

        sb.Append("</tbody>\n</table>\n");
        sb.Append("<p class=\"muted\">").Append(E(BatteryMemoryParser.TimingsUnavailable)).Append("</p>\n");
    }

    private static void AppendBattery(StringBuilder sb, ReportData data)
    {
        var b = data?.Hardware?.BatteryInfo;
        if (b == null || !b.Present) return;

        sb.Append("<section class=\"card\" id=\"battery\">\n<h2>Батарея</h2>\n<table class=\"kv\">\n");
        Row(sb, "Модель", b.Name);
        Row(sb, "Производитель", b.Manufacturer);
        Row(sb, "Заряд", b.ChargePct.HasValue ? FormatNumber(b.ChargePct.Value) + " %" : "");
        Row(sb, "Износ", b.WearPct.HasValue ? FormatNumber(b.WearPct.Value) + " %" : "");
        Row(sb, "Остаточная ёмкость", b.HealthPct.HasValue ? FormatNumber(b.HealthPct.Value) + " %" : "");
        Row(sb, "Статус", b.Status);
        Row(sb, "Проектная ёмкость", FormatCapacity(b.DesignCapacity));
        Row(sb, "Полная ёмкость", FormatCapacity(b.FullChargeCapacity));
        AddIfPresent(sb, "Циклы заряда", b.CycleCount > 0 ? b.CycleCount.ToString(Inv) : "");
        Row(sb, "Напряжение", b.Voltage.HasValue ? FormatNumber(b.Voltage.Value) + " В" : "");
        sb.Append("</table>\n</section>\n");
    }

    private static string FormatCapacity(long mWh)
    {
        if (mWh <= 0) return "";
        return mWh.ToString(Inv) + " мВт·ч (" + FormatNumber(mWh / 1000.0) + " Вт·ч)";
    }

    private static void AppendDevices(StringBuilder sb, ReportData data)
    {
        var hw = data.Hardware ?? new HardwareInfo();
        sb.Append("<section class=\"card\" id=\"devices\">\n<h2>Устройства (PnP)</h2>\n");

        var devices = SplitList(hw.Devices);
        var problemKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var problems = SplitList(hw.ProblemDevices);
        foreach (var p in problems)
        {
            var pp = SplitParts(p);
            if (pp.Count >= 2) problemKeys.Add(pp[0] + "|" + pp[1]);
        }

        if (devices.Count == 0 && problems.Count == 0)
        {
            sb.Append("<p class=\"muted\">нет данных</p>\n");
            sb.Append("</section>\n");
            return;
        }

        if (problems.Count > 0)
        {
            sb.Append("<p><span class=\"badge b-err\">Проблемные устройства: ")
              .Append(E(problems.Count.ToString(Inv))).Append("</span></p>\n");
        }

        if (devices.Count > 0)
        {
            sb.Append("<table>\n<thead><tr><th>Class</th><th>Устройство</th><th>Статус</th></tr></thead>\n<tbody>\n");
            foreach (var raw in devices)
            {
                var parts = SplitParts(raw);
                string cls = parts.Count > 0 ? parts[0] : "";
                string name = parts.Count > 1 ? parts[1] : "";
                string status = parts.Count > 2 ? parts[2] : "";

                bool isProblem = problemKeys.Contains(cls + "|" + name) ||
                                 (!string.IsNullOrEmpty(status) &&
                                  !status.Equals("OK", StringComparison.OrdinalIgnoreCase) &&
                                  !status.Equals("Degraded", StringComparison.OrdinalIgnoreCase));

                sb.Append(isProblem ? "<tr style=\"background:rgba(255,92,92,.08)\">" : "<tr>");
                sb.Append("<td>").Append(E(cls)).Append("</td>");
                sb.Append("<td>").Append(E(name)).Append("</td>");
                sb.Append("<td>");
                if (isProblem)
                    sb.Append("<span class=\"badge b-err\">").Append(E(status.Length > 0 ? status : "Error")).Append("</span>");
                else
                    sb.Append(E(status));
                sb.Append("</td></tr>\n");
            }
            sb.Append("</tbody>\n</table>\n");
        }
        else
        {
            sb.Append("<p class=\"muted\">нет данных</p>\n");
        }

        if (problems.Count > 0)
        {
            sb.Append("<h3>Проблемные устройства</h3>\n<table>\n<thead><tr><th>Class</th><th>Устройство</th><th>Код ошибки</th></tr></thead>\n<tbody>\n");
            foreach (var raw in problems)
            {
                var parts = SplitParts(raw);
                string cls = parts.Count > 0 ? parts[0] : "";
                string name = parts.Count > 1 ? parts[1] : "";
                string code = parts.Count > 2 ? parts[2] : "";
                sb.Append("<tr><td>").Append(E(cls)).Append("</td><td>").Append(E(name))
                  .Append("</td><td><span class=\"badge b-err\">").Append(E(code)).Append("</span></td></tr>\n");
            }
            sb.Append("</tbody>\n</table>\n");
        }

        sb.Append("</section>\n");
    }

    private static void AppendDrivers(StringBuilder sb, ReportData data)
    {
        var hw = data.Hardware ?? new HardwareInfo();
        sb.Append("<section class=\"card\" id=\"drivers\">\n<h2>Драйверы</h2>\n");

        var drivers = SplitList(hw.Drivers);
        if (drivers.Count == 0)
        {
            sb.Append("<p class=\"muted\">нет данных</p>\n</section>\n");
            return;
        }

        sb.Append("<table>\n<thead><tr><th>Устройство</th><th>Версия</th><th>Поставщик</th><th>Дата</th></tr></thead>\n<tbody>\n");
        foreach (var raw in drivers)
        {
            var parts = SplitParts(raw);
            string name = parts.Count > 0 ? parts[0] : "";
            string version = parts.Count > 1 ? parts[1] : "";
            string provider = parts.Count > 2 ? parts[2] : "";
            string date = parts.Count > 3 ? parts[3] : "";

            sb.Append("<tr>");
            sb.Append("<td>").Append(E(name)).Append("</td>");
            sb.Append("<td class=\"mono\">").Append(E(version)).Append("</td>");
            sb.Append("<td>").Append(E(provider)).Append("</td>");
            sb.Append("<td class=\"num\">").Append(E(date)).Append("</td>");
            sb.Append("</tr>\n");
        }
        sb.Append("</tbody>\n</table>\n</section>\n");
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
        sb.Append("<section class=\"card\" id=\"smart\">\n<h2>SMART</h2>\n");

        var list = data.Smart;
        if (list == null || list.Count == 0)
        {
            sb.Append("<p class=\"muted\">No SMART data available. Reliability counters may require administrator rights.</p>\n");
        }
        else
        {
            sb.Append("<table>\n<thead><tr>");
            sb.Append("<th>Model</th><th>Media</th><th class=\"num\">Size, GB</th><th>Health</th>");
            sb.Append("<th class=\"num\">Power on, h</th><th class=\"num\">Wear, %</th>");
            sb.Append("<th class=\"num\">Read errors</th><th class=\"num\">Write errors</th><th class=\"num\">Temp, \u00B0C</th>");
            sb.Append("</tr></thead>\n<tbody>\n");

            foreach (var disk in list)
            {
                if (disk == null) continue;
                sb.Append("<tr>");
                sb.Append("<td>").Append(E(disk.Model)).Append("</td>");
                sb.Append("<td>").Append(E(disk.MediaType)).Append("</td>");
                sb.Append("<td class=\"num\">").Append(E(disk.SizeGb.ToString(Inv))).Append("</td>");
                sb.Append("<td>").Append(HealthBadge(disk.Health)).Append("</td>");
                sb.Append("<td class=\"num\">").Append(E(disk.PowerOnHours.ToString(Inv))).Append("</td>");
                sb.Append("<td class=\"num\">").Append(E(disk.Wear.ToString(Inv))).Append("</td>");
                sb.Append("<td class=\"num\">").Append(E(disk.ReadErrors.ToString(Inv))).Append("</td>");
                sb.Append("<td class=\"num\">").Append(E(disk.WriteErrors.ToString(Inv))).Append("</td>");
                sb.Append("<td class=\"num\">").Append(disk.TemperatureC > 0 ? E(disk.TemperatureC.ToString(Inv)) : "\u2014").Append("</td>");
                sb.Append("</tr>\n");
            }

            sb.Append("</tbody>\n</table>\n");
        }

        sb.Append("</section>\n");
    }

    private static string HealthBadge(string? health)
    {
        string h = (health ?? "").Trim();
        if (h.Length == 0) return "<span class=\"badge b-mut\">Unknown</span>";
        string cls = "b-mut";
        if (h.Equals("OK", StringComparison.OrdinalIgnoreCase) || h.Equals("Healthy", StringComparison.OrdinalIgnoreCase)) cls = "b-ok";
        else if (h.IndexOf("warn", StringComparison.OrdinalIgnoreCase) >= 0) cls = "b-warn";
        else if (h.IndexOf("unhealth", StringComparison.OrdinalIgnoreCase) >= 0 || h.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0) cls = "b-err";
        return "<span class=\"badge " + cls + "\">" + E(h) + "</span>";
    }

    private static void AppendEvents(StringBuilder sb, ReportData data)
    {
        var ev = data.Events ?? new EventSummary();
        sb.Append("<section class=\"card\" id=\"events\">\n<h2>Events</h2>\n");

        sb.Append("<p>Аппаратные ошибки WHEA: <b>").Append(E(ev.WheaErrors.ToString(Inv))).Append("</b> ");
        if (ev.WheaErrors > 0)
            sb.Append("<span class=\"badge b-err\">WHEA</span>");
        else
            sb.Append("<span class=\"badge b-ok\">нет</span>");
        sb.Append("</p>\n");

        sb.Append("<div class=\"stats\">");
        sb.Append("<div class=\"stat\"><div class=\"v\">").Append(E(ev.TotalErrors.ToString(Inv))).Append("</div><div class=\"l\">Errors</div></div>");
        sb.Append("<div class=\"stat\"><div class=\"v\">").Append(E(ev.TotalWarnings.ToString(Inv))).Append("</div><div class=\"l\">Warnings</div></div>");
        sb.Append("<div class=\"stat\"><div class=\"v\">").Append(E((ev.Items != null ? ev.Items.Count : 0).ToString(Inv))).Append("</div><div class=\"l\">Listed</div></div>");
        sb.Append("</div>\n");

        sb.Append("<h3>Группы событий</h3>\n");
        if (ev.Groups != null && ev.Groups.Count > 0)
        {
            sb.Append("<table>\n<thead><tr><th>Источник</th><th class=\"num\">Кол-во</th><th>Пояснение</th><th>Пример</th></tr></thead>\n<tbody>\n");
            foreach (var g in ev.Groups)
            {
                if (g == null) continue;
                sb.Append("<tr>");
                sb.Append("<td>").Append(E(g.Provider)).Append("</td>");
                sb.Append("<td class=\"num\">").Append(E(g.Count.ToString(Inv))).Append("</td>");
                sb.Append("<td>").Append(E(g.Explanation)).Append("</td>");
                sb.Append("<td class=\"msg mono\">").Append(E(g.Sample)).Append("</td>");
                sb.Append("</tr>\n");
            }
            sb.Append("</tbody>\n</table>\n");
        }
        else
        {
            sb.Append("<p class=\"muted\">Групп событий нет.</p>\n");
        }

        sb.Append("<h3>Top providers</h3>\n");
        if (ev.TopProviders != null && ev.TopProviders.Count > 0)
        {
            sb.Append("<div>");
            foreach (var p in ev.TopProviders)
            {
                if (p == null) continue;
                sb.Append("<span class=\"chip\">").Append(E(p)).Append("</span>");
            }
            sb.Append("</div>\n");
        }
        else
        {
            sb.Append("<p class=\"muted\">No errors or warnings recorded for the selected period.</p>\n");
        }

        sb.Append("<h3>Latest events</h3>\n");
        if (ev.Items != null && ev.Items.Count > 0)
        {
            sb.Append("<table>\n<thead><tr><th>Time</th><th>Provider</th><th class=\"num\">ID</th><th>Level</th><th>Message</th></tr></thead>\n<tbody>\n");
            foreach (var item in ev.Items)
            {
                if (item == null) continue;
                string time;
                try { time = item.Time.ToString("yyyy-MM-dd HH:mm:ss", Inv); }
                catch { time = ""; }

                sb.Append("<tr>");
                sb.Append("<td class=\"num\">").Append(E(time)).Append("</td>");
                sb.Append("<td>").Append(E(item.Provider)).Append("</td>");
                sb.Append("<td class=\"num\">").Append(E(item.Id.ToString(Inv))).Append("</td>");
                sb.Append("<td>").Append(LevelBadge(item.Level)).Append("</td>");
                sb.Append("<td class=\"msg mono\">").Append(E(item.Message)).Append("</td>");
                sb.Append("</tr>\n");
            }
            sb.Append("</tbody>\n</table>\n");
        }
        else
        {
            sb.Append("<p class=\"muted\">No events.</p>\n");
        }

        sb.Append("</section>\n");
    }

    private static string LevelBadge(int level)
    {
        string label, cls;
        switch (level)
        {
            case 1: label = "Error"; cls = "b-err"; break;
            case 2: label = "Critical"; cls = "b-err"; break;
            case 3: label = "Warning"; cls = "b-warn"; break;
            default: label = level.ToString(Inv); cls = "b-mut"; break;
        }
        return "<span class=\"badge " + cls + "\">" + E(label) + "</span>";
    }

    private static void AppendStress(StringBuilder sb, ReportData data)
    {
        sb.Append("<section class=\"card\" id=\"stress\">\n<h2>Stress</h2>\n");

        var list = data.Stress;
        if (list == null || list.Count == 0)
        {
            sb.Append("<p class=\"muted\">No stress test results.</p>\n</section>\n");
            return;
        }

        int rendered = 0;
        foreach (var item in list)
        {
            if (item == null) continue;
            try
            {
                AppendStressItem(sb, item);
                rendered++;
            }
            catch (Exception ex) { Warn("stress item", ex); }
        }

        if (rendered == 0) sb.Append("<p class=\"muted\">No stress test results.</p>\n");
        sb.Append("</section>\n");
    }

    private static void AppendStressItem(StringBuilder sb, object item)
    {
        if (item is string text)
        {
            sb.Append("<div class=\"stress-item\"><div class=\"mono\">").Append(E(text)).Append("</div></div>\n");
            return;
        }

        object? kindObj = GetMember(item, "Kind", "KindName", "Name");
        string kind = kindObj != null ? FormatValue(kindObj) : "";
        string summary = FormatValue(GetMember(item, "Summary"));
        if (summary.Length == 0 && kind.Length == 0 && GetMember(item, "AvgTempC", "Duration", "Errors") == null)
        {
            // Unknown object shape: fall back to its string representation.
            string repr = "";
            try { repr = item.ToString() ?? ""; } catch { }
            sb.Append("<div class=\"stress-item\"><div class=\"mono\">").Append(E(repr)).Append("</div></div>\n");
            return;
        }

        bool stopped = ToBool(GetMember(item, "StoppedByTemperature"));
        int errors = (int)ToDouble(GetMember(item, "Errors"));

        sb.Append("<div class=\"stress-item\">\n<div class=\"head\">");
        sb.Append("<div class=\"title\">").Append(E(kind.Length > 0 ? kind : "Stress test")).Append("</div>");
        sb.Append("<div>");
        if (stopped) sb.Append("<span class=\"badge b-err\">Stopped by temperature</span> ");
        sb.Append(errors > 0 ? "<span class=\"badge b-err\">Errors: " + E(errors.ToString(Inv)) + "</span>"
                             : "<span class=\"badge b-ok\">Errors: 0</span>");
        sb.Append("</div></div>\n");

        if (summary.Length > 0)
            sb.Append("<p style=\"margin:0 0 10px\">").Append(E(summary)).Append("</p>\n");

        sb.Append("<table>\n");
        AddIfPresent(sb, "Duration", FormatDuration(GetMember(item, "Duration")));
        AddIfPresent(sb, "Errors", GetMember(item, "Errors") != null ? errors.ToString(Inv) : "");
        AddIfPresent(sb, "Min temperature", FormatTemp(GetMember(item, "MinTempC")));
        AddIfPresent(sb, "Max temperature", FormatTemp(GetMember(item, "MaxTempC")));
        AddIfPresent(sb, "Avg temperature", FormatTemp(GetMember(item, "AvgTempC")));
        AddIfPresent(sb, "Avg CPU load", FormatPercent(GetMember(item, "AvgCpuLoadPct")));
        AddIfPresent(sb, "Avg CPU clock", FormatClock(GetMember(item, "AvgCpuClockMhz")));
        AddIfPresent(sb, "Throughput", FormatThroughput(GetMember(item, "ThroughputAvg"), GetMember(item, "ThroughputUnit")));
        AddIfPresent(sb, "Stopped by temperature", stopped ? "yes" : "no");
        int samplesCount = CountOf(GetMember(item, "Samples"));
        if (samplesCount >= 0) AddIfPresent(sb, "Samples", samplesCount.ToString(Inv));
        sb.Append("</table>\n</div>\n");
    }

    private static void AppendBenchmarks(StringBuilder sb, ReportData data)
    {
        sb.Append("<section class=\"card\" id=\"benchmarks\">\n<h2>Benchmarks</h2>\n");

        var list = data.Benchmarks;
        if (list == null || list.Count == 0)
        {
            sb.Append("<p class=\"muted\">No benchmark results.</p>\n</section>\n");
            return;
        }

        sb.Append("<table>\n<thead><tr><th>Benchmark</th><th class=\"num\">Score</th><th>Unit</th><th>Details</th></tr></thead>\n<tbody>\n");
        int rendered = 0;
        foreach (var item in list)
        {
            if (item == null) continue;
            try
            {
                if (item is string s)
                {
                    sb.Append("<tr><td colspan=\"4\" class=\"mono\">").Append(E(s)).Append("</td></tr>\n");
                    rendered++;
                    continue;
                }

                string name = FormatValue(GetMember(item, "Name"));
                string score = FormatNumberValue(GetMember(item, "Score"));
                string unit = FormatValue(GetMember(item, "Unit"));
                string details = FormatValue(GetMember(item, "Details"));

                if (name.Length == 0 && score.Length == 0 && details.Length == 0)
                {
                    string repr = "";
                    try { repr = item.ToString() ?? ""; } catch { }
                    sb.Append("<tr><td colspan=\"4\" class=\"mono\">").Append(E(repr)).Append("</td></tr>\n");
                }
                else
                {
                    sb.Append("<tr>");
                    sb.Append("<td>").Append(E(name)).Append("</td>");
                    sb.Append("<td class=\"num\">").Append(E(score)).Append("</td>");
                    sb.Append("<td>").Append(E(unit)).Append("</td>");
                    sb.Append("<td class=\"muted\">").Append(E(details)).Append("</td>");
                    sb.Append("</tr>\n");
                }
                rendered++;
            }
            catch (Exception ex) { Warn("benchmark item", ex); }
        }
        sb.Append("</tbody>\n</table>\n</section>\n");
    }

    private static void AppendSensors(StringBuilder sb, ReportData data)
    {
        sb.Append("<section class=\"card\" id=\"sensors\">\n<h2>Датчики</h2>\n");
        var list = data.Sensors;
        if (list == null || list.Count == 0)
        {
            sb.Append("<p class=\"muted\">Нет данных датчиков.</p>\n</section>\n");
            return;
        }
        sb.Append("<table class=\"grid\"><thead><tr><th>Устройство</th><th>Датчик</th><th>Значение</th><th>Ед.</th></tr></thead><tbody>\n");
        foreach (var s in list)
        {
            if (s is null) continue;
            sb.Append("<tr><td>").Append(E(s.Hardware)).Append("</td><td>").Append(E(s.Name)).Append("</td><td>")
              .Append(E(FormatNumber(s.Value))).Append("</td><td>").Append(E(s.Unit)).Append("</td></tr>\n");
        }
        sb.Append("</tbody></table>\n</section>\n");
    }

    private static void AppendVerdict(StringBuilder sb, ReportData data)
    {
        sb.Append("<section class=\"card\" id=\"verdict\">\n<h2>Verdict</h2>\n");

        var details = data.VerdictDetails;
        bool hasDetails = details != null && details.Count > 0;
        if (hasDetails)
        {
            sb.Append("<table class=\"grid\"><thead><tr><th>Область</th><th>Статус</th><th>Детали</th></tr></thead><tbody>\n");
            foreach (var v in details!)
            {
                if (v is null) continue;
                string cls = (v.Status ?? "").ToLowerInvariant() switch
                {
                    "ok" => "b-ok",
                    "warning" => "b-warn",
                    "critical" => "b-err",
                    _ => "b-mut"
                };
                sb.Append("<tr><td>").Append(E(v.Area)).Append("</td><td><span class=\"badge ").Append(cls).Append("\">")
                  .Append(E(v.Title)).Append("</span></td><td>").Append(E(v.Detail)).Append("</td></tr>\n");
            }
            sb.Append("</tbody></table>\n");
        }

        var verdict = data.Verdict;
        if (verdict == null || verdict.Count == 0)
        {
            if (!hasDetails)
                sb.Append("<p class=\"muted\">No verdict data.</p>\n");
        }
        else
        {
            sb.Append("<ul class=\"verdict\">\n");
            foreach (var line in verdict)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                sb.Append("<li>").Append(E(line)).Append("</li>\n");
            }
            sb.Append("</ul>\n");
        }

        sb.Append("</section>\n");
    }

    // ------------------------------------------------------------------ html helpers

    private static void Row(StringBuilder sb, string label, string? value)
    {
        string v = (value ?? "").Trim();
        if (v.Length == 0) v = "\u2014";
        sb.Append("<tr><td>").Append(E(label)).Append("</td><td>").Append(E(v)).Append("</td></tr>\n");
    }

    private static void AddIfPresent(StringBuilder sb, string label, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        sb.Append("<tr><td>").Append(E(label)).Append("</td><td>").Append(E(value)).Append("</td></tr>\n");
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

    private static string E(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        try { return WebUtility.HtmlEncode(s); }
        catch { return s; }
    }

    // ------------------------------------------------------------------ formatting

    private static string FormatNumber(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "";
        return Math.Round(v, 2).ToString("0.##", Inv);
    }

    private static string FormatNumberValue(object? v)
    {
        if (v == null) return "";
        if (v is double || v is float || v is decimal || v is int || v is long || v is short || v is byte || v is uint || v is ulong)
        {
            double d = ToDouble(v);
            return FormatNumber(d);
        }
        return FormatValue(v);
    }

    private static string FormatTemp(object? v)
    {
        if (v == null) return "";
        return FormatNumber(ToDouble(v)) + " \u00B0C";
    }

    private static string FormatPercent(object? v)
    {
        if (v == null) return "";
        return FormatNumber(ToDouble(v)) + " %";
    }

    private static string FormatClock(object? v)
    {
        if (v == null) return "";
        return FormatNumber(ToDouble(v)) + " MHz";
    }

    private static string FormatThroughput(object? avg, object? unit)
    {
        if (avg == null) return "";
        string u = FormatValue(unit);
        return (FormatNumber(ToDouble(avg)) + (u.Length > 0 ? " " + u : "")).Trim();
    }

    private static string FormatDuration(object? v)
    {
        if (v == null) return "";
        if (v is TimeSpan ts)
        {
            if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
            if (ts.TotalHours >= 1)
                return ((int)ts.TotalHours).ToString(Inv) + "h " + ts.Minutes.ToString("00", Inv) + "m " + ts.Seconds.ToString("00", Inv) + "s";
            if (ts.TotalMinutes >= 1)
                return ts.Minutes.ToString(Inv) + "m " + ts.Seconds.ToString("00", Inv) + "s";
            return ts.TotalSeconds.ToString("0.##", Inv) + "s";
        }
        return FormatValue(v);
    }

    private static string FormatValue(object? v)
    {
        if (v == null) return "";
        try
        {
            if (v is string s) return s;
            if (v is bool b) return b ? "yes" : "no";
            if (v is TimeSpan ts) return FormatDuration(ts);
            if (v is double d) return FormatNumber(d);
            if (v is float f) return FormatNumber(f);
            if (v is decimal m) return FormatNumber((double)m);
            if (v is Enum) return v.ToString() ?? "";
            return Convert.ToString(v, Inv) ?? "";
        }
        catch { return ""; }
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

    private static int CountOf(object? v)
    {
        if (v == null) return -1;
        try
        {
            if (v is ICollection c) return c.Count;
            if (v is string) return -1;
            if (v is IEnumerable e)
            {
                int n = 0;
                foreach (var _ in e) { n++; if (n > 1000000) break; }
                return n;
            }
            if (v is int i) return i;
        }
        catch { }
        return -1;
    }

    private static void Warn(string where, Exception ex)
    {
        try { System.Diagnostics.Debug.WriteLine("[AIO-ST] ReportService " + where + ": " + ex.Message); }
        catch { }
    }
}
