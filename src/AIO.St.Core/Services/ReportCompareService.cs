using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace AIO.St.Core.Services;

/// <summary>Одна строка таблицы сравнения двух отчётов.</summary>
public sealed class CompareRow
{
    public string Name { get; set; } = "";
    public string A { get; set; } = "";
    public string B { get; set; } = "";
    public string Delta { get; set; } = "";
    public bool Changed { get; set; }

    /// <summary>True, если Delta — числовая разница (+N / -N / 0), а не «изменилось»/«нет».</summary>
    public bool NumericDelta { get; set; }
}

/// <summary>Раздел сравнения (Оборудование, Вердикт, SMART, Стресс, Бенчмарки).</summary>
public sealed class CompareSection
{
    public string Title { get; set; } = "";
    public List<CompareRow> Rows { get; set; } = new();
}

/// <summary>Результат сравнения двух JSON-отчётов AIO-ST.</summary>
public sealed class CompareResult
{
    public string FileA { get; set; } = "";
    public string FileB { get; set; } = "";
    public string GeneratedA { get; set; } = "";
    public string GeneratedB { get; set; } = "";
    public List<CompareSection> Sections { get; set; } = new();

    /// <summary>Число строк с отличиями.</summary>
    public int ChangedCount
    {
        get
        {
            int n = 0;
            foreach (var s in Sections)
                foreach (var r in s.Rows)
                    if (r.Changed) n++;
            return n;
        }
    }

    /// <summary>Общее число строк во всех разделах.</summary>
    public int RowCount
    {
        get
        {
            int n = 0;
            foreach (var s in Sections) n += s.Rows.Count;
            return n;
        }
    }

    public bool HasChanges => ChangedCount > 0;
}

/// <summary>
/// Сравнивает два JSON-отчёта AIO-ST (формат <see cref="AiReportBuilder.BuildJson"/>: camelCase,
/// разделы hardware / verdictDetails / smart / stress / benchmarks) и возвращает таблицу
/// «Название | A | B | Δ» по разделам. Отсутствующий раздел или поле отображается как «—».
/// </summary>
public sealed class ReportCompareService
{
    private const string Dash = "—";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ public API

    /// <summary>Читает два JSON-файла отчётов по путям и сравнивает их.</summary>
    public CompareResult Compare(string pathA, string pathB)
    {
        if (string.IsNullOrWhiteSpace(pathA)) throw new ArgumentException("Не указан путь к первому отчёту (A).", nameof(pathA));
        if (string.IsNullOrWhiteSpace(pathB)) throw new ArgumentException("Не указан путь ко второму отчёту (B).", nameof(pathB));

        string jsonA = ReadJsonFile(pathA, "A");
        string jsonB = ReadJsonFile(pathB, "B");

        var result = CompareJson(jsonA, jsonB);
        result.FileA = SafeFullPath(pathA);
        result.FileB = SafeFullPath(pathB);
        return result;
    }

    /// <summary>Сравнивает два JSON-отчёта, переданных строками.</summary>
    public CompareResult CompareJson(string jsonA, string jsonB)
    {
        using var docA = ParseDocument(jsonA, "A");
        using var docB = ParseDocument(jsonB, "B");
        var rootA = docA.RootElement;
        var rootB = docB.RootElement;

        if (rootA.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Отчёт A: ожидается JSON-объект.");
        if (rootB.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Отчёт B: ожидается JSON-объект.");

        var result = new CompareResult
        {
            GeneratedA = FormatGenerated(GetString(rootA, "generated")),
            GeneratedB = FormatGenerated(GetString(rootB, "generated")),
        };

        result.Sections.Add(BuildHardware(rootA, rootB));
        result.Sections.Add(BuildVerdict(rootA, rootB));
        result.Sections.Add(BuildSmart(rootA, rootB));
        result.Sections.Add(BuildStress(rootA, rootB));
        result.Sections.Add(BuildBenchmarks(rootA, rootB));
        return result;
    }

    /// <summary>Сохраняет результат сравнения в самодостаточный HTML с тёмной таблицей.</summary>
    public void SaveHtml(CompareResult result, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Не указан путь для сохранения HTML.", nameof(path));
        string html = BuildHtml(result);
        string full = SafeFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(full, html, new UTF8Encoding(false));
    }

    /// <summary>Строит самодостаточный HTML (inline CSS, тёмная тема, без JS и внешних ресурсов).</summary>
    public string BuildHtml(CompareResult? result)
    {
        result ??= new CompareResult();

        var sb = new StringBuilder(16 * 1024);
        sb.Append("<!DOCTYPE html>\n<html lang=\"ru\">\n<head>\n<meta charset=\"utf-8\">\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append("<title>AIO-ST — сравнение отчётов</title>\n");
        sb.Append("<style>").Append(Css).Append("</style>\n");
        sb.Append("</head>\n<body>\n<div class=\"wrap\">\n");

        sb.Append("<header class=\"hero\">\n<div><div class=\"logo\">AIO<span>·</span>ST</div>");
        sb.Append("<div class=\"subtitle\">Сравнение отчётов — report comparison</div></div>\n");
        sb.Append("<div class=\"meta\">Отличий<b>").Append(E(result.ChangedCount.ToString(Inv)))
          .Append(" / ").Append(E(result.RowCount.ToString(Inv))).Append("</b></div>\n");
        sb.Append("</header>\n");

        sb.Append("<section class=\"card\">\n<h2>Файлы</h2>\n<table class=\"kv\">\n");
        sb.Append("<tr><td>A</td><td>").Append(E(OrDash(result.FileA)));
        if (!string.IsNullOrEmpty(result.GeneratedA))
            sb.Append(" <span class=\"muted\">· ").Append(E(result.GeneratedA)).Append("</span>");
        sb.Append("</td></tr>\n");
        sb.Append("<tr><td>B</td><td>").Append(E(OrDash(result.FileB)));
        if (!string.IsNullOrEmpty(result.GeneratedB))
            sb.Append(" <span class=\"muted\">· ").Append(E(result.GeneratedB)).Append("</span>");
        sb.Append("</td></tr>\n");
        sb.Append("</table>\n</section>\n");

        foreach (var section in result.Sections)
        {
            sb.Append("<section class=\"card\">\n<h2>").Append(E(section.Title)).Append("</h2>\n");
            sb.Append("<table class=\"cmp\">\n<thead><tr><th>Название</th><th>A</th><th>B</th><th class=\"num\">Δ</th></tr></thead>\n<tbody>\n");
            foreach (var row in section.Rows)
            {
                sb.Append(row.Changed ? "<tr class=\"chg\">" : "<tr>");
                sb.Append("<td>").Append(E(row.Name)).Append("</td>");
                sb.Append("<td>").Append(E(row.A)).Append("</td>");
                sb.Append("<td>").Append(E(row.B)).Append("</td>");
                sb.Append("<td class=\"num ").Append(row.Changed ? "d-chg" : "d-same").Append("\">")
                  .Append(E(row.Delta)).Append("</td></tr>\n");
            }
            sb.Append("</tbody>\n</table>\n</section>\n");
        }

        sb.Append("<footer>AIO-ST — All-in-One Stress Test · report comparison · generated locally · no external resources</footer>\n");
        sb.Append("</div>\n</body>\n</html>\n");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ sections

    private static CompareSection BuildHardware(JsonElement rootA, JsonElement rootB)
    {
        var section = new CompareSection { Title = "Оборудование" };
        JsonElement? hwA = Prop(rootA, "hardware");
        JsonElement? hwB = Prop(rootB, "hardware");

        section.Rows.Add(StringRow("ОС", Os(hwA), Os(hwB)));
        section.Rows.Add(StringRow("CPU", GetString(hwA, "cpuName"), GetString(hwB, "cpuName")));
        section.Rows.Add(StringRow("Ядра / потоки", CoresThreads(hwA), CoresThreads(hwB)));
        section.Rows.Add(StringRow("GPU", GetString(hwA, "gpus"), GetString(hwB, "gpus")));
        section.Rows.Add(NumberRow("RAM, ГБ", GetNumber(hwA, "ramTotalGb"), GetNumber(hwB, "ramTotalGb"), 1));
        section.Rows.Add(StringRow("Модули памяти", GetString(hwA, "ramModules"), GetString(hwB, "ramModules")));
        section.Rows.Add(StringRow("Диски", GetString(hwA, "disks"), GetString(hwB, "disks")));
        section.Rows.Add(StringRow("Плата", Board(hwA), Board(hwB)));
        section.Rows.Add(StringRow("BIOS", Bios(hwA), Bios(hwB)));
        section.Rows.Add(StringRow("Хост", GetString(hwA, "hostName"), GetString(hwB, "hostName")));
        return section;
    }

    private static CompareSection BuildVerdict(JsonElement rootA, JsonElement rootB)
    {
        var section = new CompareSection { Title = "Вердикт" };
        var listA = GetObjectArray(rootA, "verdictDetails");
        var listB = GetObjectArray(rootB, "verdictDetails");

        if (listA.Count == 0 && listB.Count == 0)
        {
            section.Rows.Add(MissingRow("Вердикт"));
            return section;
        }

        var areas = new List<string>();
        foreach (var v in listA)
        {
            string area = GetString(v, "area");
            if (area.Length > 0 && !ContainsIgnoreCase(areas, area)) areas.Add(area);
        }
        foreach (var v in listB)
        {
            string area = GetString(v, "area");
            if (area.Length > 0 && !ContainsIgnoreCase(areas, area)) areas.Add(area);
        }

        foreach (var area in areas)
        {
            section.Rows.Add(StringRow(area, VerdictStatus(listA, area), VerdictStatus(listB, area)));
        }

        if (section.Rows.Count == 0) section.Rows.Add(MissingRow("Вердикт"));
        return section;
    }

    private static CompareSection BuildSmart(JsonElement rootA, JsonElement rootB)
    {
        var section = new CompareSection { Title = "SMART" };
        var listA = GetObjectArray(rootA, "smart");
        var listB = GetObjectArray(rootB, "smart");

        if (listA.Count == 0 && listB.Count == 0)
        {
            section.Rows.Add(MissingRow("SMART"));
            return section;
        }

        var models = new List<string>();
        var mapA = IndexBy(listA, "model", models);
        var mapB = IndexBy(listB, "model", models);

        foreach (var model in models)
        {
            bool hasA = mapA.TryGetValue(model, out var diskA);
            bool hasB = mapB.TryGetValue(model, out var diskB);
            string label = model == Dash ? "Диск" : model;

            section.Rows.Add(NumberRow(label + " — температура, °C",
                hasA ? TempOrNull(diskA, "temperatureC") : null,
                hasB ? TempOrNull(diskB, "temperatureC") : null, 0));

            section.Rows.Add(NumberRow(label + " — износ, %",
                hasA ? GetNumber(diskA, "wear") : null,
                hasB ? GetNumber(diskB, "wear") : null, 0));

            section.Rows.Add(StringRow(label + " — здоровье",
                hasA ? GetString(diskA, "health") : "",
                hasB ? GetString(diskB, "health") : ""));
        }

        return section;
    }

    private static CompareSection BuildStress(JsonElement rootA, JsonElement rootB)
    {
        var section = new CompareSection { Title = "Стресс" };
        var listA = GetObjectArray(rootA, "stress");
        var listB = GetObjectArray(rootB, "stress");

        if (listA.Count == 0 && listB.Count == 0)
        {
            section.Rows.Add(MissingRow("Стресс"));
            return section;
        }

        // «Последние результаты»: по каждому виду нагрузки берём последний элемент списка.
        var kinds = new List<string>();
        var mapA = LastByKind(listA, kinds);
        var mapB = LastByKind(listB, kinds);

        foreach (var kind in kinds)
        {
            bool hasA = mapA.TryGetValue(kind, out var resA);
            bool hasB = mapB.TryGetValue(kind, out var resB);
            string label = KindLabel(kind);

            section.Rows.Add(NumberRow(label + ": ошибок",
                hasA ? GetNumber(resA, "errors") : null,
                hasB ? GetNumber(resB, "errors") : null, 0));

            section.Rows.Add(NumberRow(label + ": макс. температура, °C",
                hasA ? TempOrNull(resA, "maxTempC") : null,
                hasB ? TempOrNull(resB, "maxTempC") : null, 1));

            section.Rows.Add(NumberRow(label + ": средняя температура, °C",
                hasA ? TempOrNull(resA, "avgTempC") : null,
                hasB ? TempOrNull(resB, "avgTempC") : null, 1));

            section.Rows.Add(StringRow(label + ": вердикт",
                hasA ? StressVerdict(resA) : "",
                hasB ? StressVerdict(resB) : ""));
        }

        return section;
    }

    private static CompareSection BuildBenchmarks(JsonElement rootA, JsonElement rootB)
    {
        var section = new CompareSection { Title = "Бенчмарки" };
        var listA = GetObjectArray(rootA, "benchmarks");
        var listB = GetObjectArray(rootB, "benchmarks");

        if (listA.Count == 0 && listB.Count == 0)
        {
            section.Rows.Add(MissingRow("Бенчмарки"));
            return section;
        }

        var names = new List<string>();
        var mapA = IndexBy(listA, "name", names);
        var mapB = IndexBy(listB, "name", names);

        foreach (var name in names)
        {
            bool hasA = mapA.TryGetValue(name, out var benchA);
            bool hasB = mapB.TryGetValue(name, out var benchB);
            string unit = hasA ? GetString(benchA, "unit") : "";
            if (unit.Length == 0 && hasB) unit = GetString(benchB, "unit");
            string label = name == Dash ? "Тест" : name;
            if (unit.Length > 0) label += " (" + unit + ")";

            section.Rows.Add(NumberRow(label,
                hasA ? GetNumber(benchA, "score") : null,
                hasB ? GetNumber(benchB, "score") : null, 2));
        }

        return section;
    }

    // ------------------------------------------------------------------ row helpers

    private static CompareRow MissingRow(string name) => new()
    {
        Name = name,
        A = Dash,
        B = Dash,
        Delta = Dash,
        Changed = false,
    };

    private static CompareRow StringRow(string name, string? a, string? b)
    {
        string va = OrDash(a);
        string vb = OrDash(b);
        bool bothMissing = va == Dash && vb == Dash;
        bool changed = !bothMissing && !string.Equals(va, vb, StringComparison.Ordinal);
        return new CompareRow
        {
            Name = name,
            A = va,
            B = vb,
            Changed = changed,
            Delta = bothMissing ? Dash : (changed ? "изменилось" : "нет"),
        };
    }

    private static CompareRow NumberRow(string name, double? a, double? b, int decimals)
    {
        if (!a.HasValue && !b.HasValue) return MissingRow(name);

        string fmt = NumberFormat(decimals);
        string fa = a.HasValue ? FormatNumber(a.Value, decimals, fmt) : Dash;
        string fb = b.HasValue ? FormatNumber(b.Value, decimals, fmt) : Dash;

        if (!a.HasValue || !b.HasValue)
        {
            return new CompareRow { Name = name, A = fa, B = fb, Delta = Dash, Changed = true, NumericDelta = false };
        }

        double diff = Math.Round(b.Value - a.Value, decimals);
        bool changed = Math.Abs(diff) > 1e-9;
        string delta = !changed ? "0" : (diff > 0 ? "+" : "") + diff.ToString(fmt, Inv);

        return new CompareRow { Name = name, A = fa, B = fb, Delta = delta, Changed = changed, NumericDelta = true };
    }

    private static string NumberFormat(int decimals)
    {
        if (decimals <= 0) return "0";
        return "0." + new string('#', decimals);
    }

    private static string FormatNumber(double value, int decimals, string fmt)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return Dash;
        return Math.Round(value, decimals).ToString(fmt, Inv);
    }

    // ------------------------------------------------------------------ field helpers

    private static string Os(JsonElement? hw)
    {
        string caption = GetString(hw, "osCaption");
        string build = GetString(hw, "osBuild");
        if (caption.Length == 0 && build.Length == 0) return "";
        if (caption.Length == 0) return build;
        if (build.Length == 0) return caption;
        return caption + " · build " + build;
    }

    private static string CoresThreads(JsonElement? hw)
    {
        double? cores = GetNumber(hw, "cpuCores");
        double? threads = GetNumber(hw, "cpuThreads");
        bool hasCores = cores.HasValue && cores.Value > 0;
        bool hasThreads = threads.HasValue && threads.Value > 0;
        if (!hasCores && !hasThreads) return "";
        string c = hasCores ? ((int)Math.Round(cores!.Value)).ToString(Inv) : Dash;
        string t = hasThreads ? ((int)Math.Round(threads!.Value)).ToString(Inv) : c;
        return c + " / " + t;
    }

    private static string Board(JsonElement? hw)
    {
        string maker = GetString(hw, "boardManufacturer");
        string product = GetString(hw, "boardProduct");
        if (maker.Length == 0) return product;
        if (product.Length == 0) return maker;
        return maker + " / " + product;
    }

    private static string Bios(JsonElement? hw)
    {
        string version = GetString(hw, "biosVersion");
        string date = GetString(hw, "biosDate");
        if (version.Length == 0) return date;
        if (date.Length == 0) return version;
        return version + " · " + date;
    }

    private static string VerdictStatus(List<JsonElement> list, string area)
    {
        foreach (var v in list)
        {
            if (string.Equals(GetString(v, "area"), area, StringComparison.OrdinalIgnoreCase))
                return GetString(v, "status");
        }
        return "";
    }

    private static string StressVerdict(JsonElement item)
    {
        bool stopped = GetBool(item, "stoppedByTemperature");
        double? errorsRaw = GetNumber(item, "errors");
        int errors = errorsRaw.HasValue ? (int)Math.Round(errorsRaw.Value) : 0;
        if (stopped) return "Остановлен по температуре";
        if (errors > 0) return "Ошибки: " + errors.ToString(Inv);
        return "OK";
    }

    private static string KindLabel(string kind)
    {
        string raw = (kind ?? "").Trim();
        if (raw.Length == 0) return "Стресс";
        switch (raw.ToLowerInvariant())
        {
            case "cpu": return "CPU";
            case "cpuram": return "CPU+RAM";
            case "memory": return "Память";
            case "gpu": return "GPU";
            case "gpucompute": return "GPU Compute";
            case "vram": return "VRAM";
            case "disk": return "Диск";
            case "power": return "Питание";
            case "network": return "Сеть";
            default: return raw;
        }
    }

    private static Dictionary<string, JsonElement> IndexBy(List<JsonElement> items, string keyField, List<string> keys)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            string key = GetString(item, keyField);
            if (key.Length == 0) key = Dash;
            map[key] = item;
            if (!ContainsIgnoreCase(keys, key)) keys.Add(key);
        }
        return map;
    }

    private static Dictionary<string, JsonElement> LastByKind(List<JsonElement> items, List<string> kinds)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            string kind = GetString(item, "kind");
            if (kind.Length == 0) kind = Dash;
            map[kind] = item; // последний результат по виду перекрывает предыдущие
            if (!ContainsIgnoreCase(kinds, kind)) kinds.Add(kind);
        }
        return map;
    }

    private static bool ContainsIgnoreCase(List<string> list, string value)
    {
        foreach (var item in list)
            if (string.Equals(item, value, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // ------------------------------------------------------------------ json helpers

    private static JsonDocument ParseDocument(string? json, string label)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException($"Отчёт {label}: пустое содержимое.");
        try
        {
            return JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Отчёт {label}: некорректный JSON ({ex.Message}).");
        }
    }

    private static string ReadJsonFile(string path, string label)
    {
        string full = SafeFullPath(path);
        if (!File.Exists(full))
            throw new FileNotFoundException($"Отчёт {label}: файл не найден — {full}", full);
        try
        {
            return File.ReadAllText(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"Отчёт {label}: не удалось прочитать файл — {ex.Message}");
        }
    }

    private static JsonElement? Prop(JsonElement? obj, string name)
    {
        if (!obj.HasValue) return null;
        var element = obj.Value;
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in element.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                return p.Value;
        }
        return null;
    }

    private static string GetString(JsonElement? obj, string name)
    {
        var value = Prop(obj, name);
        if (!value.HasValue) return "";
        var v = value.Value;
        switch (v.ValueKind)
        {
            case JsonValueKind.String: return (v.GetString() ?? "").Trim();
            case JsonValueKind.Number: return v.GetRawText();
            case JsonValueKind.True: return "true";
            case JsonValueKind.False: return "false";
            default: return "";
        }
    }

    private static double? GetNumber(JsonElement? obj, string name)
    {
        var value = Prop(obj, name);
        if (!value.HasValue) return null;
        var v = value.Value;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && !double.IsNaN(d) && !double.IsInfinity(d))
            return d;
        if (v.ValueKind == JsonValueKind.String &&
            double.TryParse(v.GetString(), NumberStyles.Float, Inv, out double parsed) &&
            !double.IsNaN(parsed) && !double.IsInfinity(parsed))
            return parsed;
        return null;
    }

    /// <summary>Температура: 0 и отрицательные значения в отчёте означают «нет данных».</summary>
    private static double? TempOrNull(JsonElement? obj, string name)
    {
        double? value = GetNumber(obj, name);
        return value.HasValue && value.Value > 0 ? value : null;
    }

    private static bool GetBool(JsonElement? obj, string name)
    {
        var value = Prop(obj, name);
        if (!value.HasValue) return false;
        var v = value.Value;
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        if (v.ValueKind == JsonValueKind.String) return string.Equals(v.GetString(), "true", StringComparison.OrdinalIgnoreCase);
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d)) return d != 0;
        return false;
    }

    private static List<JsonElement> GetObjectArray(JsonElement root, string name)
    {
        var list = new List<JsonElement>();
        var value = Prop(root, name);
        if (!value.HasValue || value.Value.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in value.Value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object) list.Add(item);
        }
        return list;
    }

    private static string FormatGenerated(string raw)
    {
        string s = (raw ?? "").Trim();
        if (s.Length == 0) return "";
        int t = s.IndexOf('T');
        if (t > 0) s = s.Substring(0, t) + " " + s.Substring(t + 1);
        if (s.Length > 19) s = s.Substring(0, 19);
        return s;
    }

    private static string OrDash(string? value)
    {
        string s = (value ?? "").Trim();
        return s.Length == 0 ? Dash : s;
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }

    private static string E(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        try { return WebUtility.HtmlEncode(s); }
        catch { return s; }
    }

    // ------------------------------------------------------------------ html style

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
section.card{background:var(--card);border:1px solid var(--border);border-radius:12px;padding:20px 22px;margin-top:18px}
h2{margin:0 0 14px;font-size:16px;font-weight:600;letter-spacing:.3px;display:flex;align-items:center;gap:10px}
h2:before{content:'';width:4px;height:16px;border-radius:2px;background:var(--accent);display:inline-block}
table{width:100%;border-collapse:collapse;font-size:13px}
th{text-align:left;color:var(--muted);font-weight:600;font-size:11px;text-transform:uppercase;letter-spacing:.6px;padding:8px 10px;border-bottom:1px solid var(--border);white-space:nowrap}
td{padding:8px 10px;border-bottom:1px solid #232830;vertical-align:top;word-break:break-word}
tr:last-child td{border-bottom:none}
td.num,th.num{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}
table.kv td:first-child{color:var(--muted);width:60px;white-space:nowrap}
table.cmp td:first-child{width:42%}
table.cmp tr.chg{background:rgba(79,140,255,.08)}
table.cmp tr.chg td:first-child{box-shadow:inset 3px 0 0 var(--accent)}
td.d-chg{color:var(--warn);font-weight:600}
td.d-same{color:var(--muted)}
.muted{color:var(--muted)}
footer{margin-top:26px;text-align:center;color:#5d6675;font-size:11px}
@media print{body{background:#14171c;-webkit-print-color-adjust:exact;print-color-adjust:exact}section.card{break-inside:avoid}}
";
}
