using System.Globalization;
using AIO.St.Core.Models;

namespace AIO.St.App.Services;

/// <summary>One sensor offered for the desktop widget (checkbox row in Settings).</summary>
public sealed class WidgetSensorEntry
{
    public string Id { get; init; } = string.Empty;
    public string Hardware { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public SensorKind Kind { get; init; }

    /// <summary>Full label like the monitoring table: "Hardware · Name (unit)".</summary>
    public string Label => string.IsNullOrEmpty(Unit)
        ? $"{Hardware} · {Name}".Trim()
        : $"{Hardware} · {Name} ({Unit})".Trim();

    /// <summary>Short label for the narrow widget row: the sensor name (trimmed).</summary>
    public string ShortLabel => WidgetSensors.ShortenName(Name);

    public override string ToString() => Label;
}

/// <summary>
/// Pure (no WPF) widget sensor catalog and formatting helpers:
/// arbitrary sensors identified by "hw|name" (or "hw|name|Kind" when the same name is
/// reused for different sensor kinds), legacy metric migration (cputemp/cpuload/...) and
/// value formatting by sensor unit. Shared by WidgetWindow, SettingsViewModel and tests.
/// </summary>
public static class WidgetSensors
{
    public const int MaxItems = 12;

    /// <summary>Legacy metric keys stored in old widget.json files.</summary>
    public static readonly string[] LegacyKeys =
    {
        "cputemp", "cpuload", "cpufreq", "gputemp", "gpuload", "ram"
    };

    /// <summary>Default widget selection: CPU temp/load + GPU temp/load (legacy tokens resolved to real sensors).</summary>
    public static readonly string[] DefaultLegacyTokens = { "cputemp", "cpuload", "gputemp", "gpuload" };

    private static readonly HashSet<string> LegacySet = new(LegacyKeys, StringComparer.OrdinalIgnoreCase);

    public static bool IsLegacyToken(string? token) =>
        !string.IsNullOrWhiteSpace(token) && LegacySet.Contains(token.Trim());

    /// <summary>Builds the sensor id: "hw|name" (plus "|Kind" when that hw/name is shared by several kinds).</summary>
    public static string MakeBaseId(SensorItem item) =>
        $"{(item.Hardware ?? string.Empty).Trim()}|{(item.Name ?? string.Empty).Trim()}";

    /// <summary>A valid widget item is a legacy token or "hw|name" / "hw|name|Kind".</summary>
    public static bool IsValidSensorId(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        string t = token.Trim();
        if (IsLegacyToken(t)) return true;
        int first = t.IndexOf('|');
        if (first <= 0 || first >= t.Length - 1) return false;
        string hw = t[..first].Trim();
        int last = t.LastIndexOf('|');
        string name = last == first ? t[(first + 1)..].Trim() : t[(first + 1)..last].Trim();
        if (hw.Length == 0 || name.Length == 0) return false;
        if (last != first)
        {
            string kindPart = t[(last + 1)..].Trim();
            if (!Enum.TryParse<SensorKind>(kindPart, true, out _)) return false;
        }
        return true;
    }

    /// <summary>Id for a concrete reading; includes the kind suffix only on hw|name collisions.</summary>
    public static string IdFor(SensorItem item, IReadOnlyList<SensorItem>? all)
    {
        string baseId = MakeBaseId(item);
        if (all is null || all.Count == 0) return baseId;
        var kinds = new HashSet<SensorKind>();
        foreach (var s in all)
        {
            if (s is null) continue;
            if (string.Equals(MakeBaseId(s), baseId, StringComparison.OrdinalIgnoreCase))
                kinds.Add(s.Kind);
        }
        return kinds.Count > 1 ? baseId + "|" + item.Kind : baseId;
    }

    /// <summary>Parses "hw|name" or "hw|name|Kind" (null kind for the two-part form).</summary>
    public static bool TryParseId(string? id, out string hardware, out string name, out SensorKind? kind)
    {
        hardware = string.Empty;
        name = string.Empty;
        kind = null;
        if (string.IsNullOrWhiteSpace(id)) return false;
        string t = id.Trim();
        int first = t.IndexOf('|');
        if (first <= 0 || first >= t.Length - 1) return false;
        hardware = t[..first].Trim();
        int last = t.LastIndexOf('|');
        if (last != first)
        {
            string kindPart = t[(last + 1)..].Trim();
            if (Enum.TryParse<SensorKind>(kindPart, true, out var parsed))
            {
                kind = parsed;
                name = t[(first + 1)..last].Trim();
            }
            else
            {
                name = t[(first + 1)..].Trim();
            }
        }
        else
        {
            name = t[(first + 1)..].Trim();
        }
        return hardware.Length > 0 && name.Length > 0;
    }

    /// <summary>All sensors of the service as widget catalog entries (deduplicated by id, stable order).</summary>
    public static List<WidgetSensorEntry> BuildCatalog(IReadOnlyList<SensorItem>? items)
    {
        var result = new List<WidgetSensorEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (items is null) return result;
        foreach (var s in items)
        {
            if (s is null) continue;
            string id = IdFor(s, items);
            if (!seen.Add(id)) continue;
            result.Add(new WidgetSensorEntry
            {
                Id = id,
                Hardware = s.Hardware ?? string.Empty,
                Name = s.Name ?? string.Empty,
                Unit = s.Unit ?? string.Empty,
                Kind = s.Kind
            });
        }
        return result;
    }

    /// <summary>Finds the current reading for a widget item id; null when the sensor is absent.</summary>
    public static SensorItem? FindReading(IReadOnlyList<SensorItem>? items, string? id)
    {
        if (items is null || items.Count == 0) return null;
        if (!TryParseId(id, out var hw, out var name, out var kind)) return null;
        foreach (var s in items)
        {
            if (s is null) continue;
            if (kind.HasValue && s.Kind != kind.Value) continue;
            if (!string.Equals((s.Hardware ?? string.Empty).Trim(), hw, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.Equals((s.Name ?? string.Empty).Trim(), name, StringComparison.OrdinalIgnoreCase)) continue;
            return s;
        }
        return null;
    }

    /// <summary>Short widget row label: sensor name, capped at 14 chars (the full label lives in the tooltip).</summary>
    public static string ShortenName(string? name)
    {
        string n = (name ?? string.Empty).Trim();
        if (n.Length <= 14) return n;
        return n[..13].TrimEnd() + "…";
    }

    /// <summary>Label for a row id (falls back to the name part of the id when the sensor is not present).</summary>
    public static string ShortLabel(SensorItem? sensor, string? id)
    {
        if (sensor is not null) return ShortenName(sensor.Name);
        if (IsLegacyToken(id))
        {
            return id!.Trim().ToLowerInvariant() switch
            {
                "cputemp" or "cpuload" or "cpufreq" => "CPU",
                "gputemp" or "gpuload" => "GPU",
                "ram" => "RAM",
                _ => string.Empty
            };
        }
        if (TryParseId(id, out _, out var name, out _)) return ShortenName(name);
        return string.Empty;
    }

    /// <summary>Full sensor label for tooltips ("Hardware · Name (unit)").</summary>
    public static string FullLabel(SensorItem? sensor, string? id)
    {
        if (sensor is not null)
        {
            string unit = string.IsNullOrEmpty(sensor.Unit) ? string.Empty : $" ({sensor.Unit})";
            return $"{(sensor.Hardware ?? string.Empty).Trim()} · {(sensor.Name ?? string.Empty).Trim()}{unit}";
        }
        if (TryParseId(id, out var hw, out var name, out _)) return $"{hw} · {name}";
        return id ?? string.Empty;
    }

    /// <summary>Formats a sensor value by its unit: %, °C, MHz→GHz, V, W, RPM, other units.</summary>
    public static string FormatValue(SensorItem? sensor, string ghzUnit = "ГГц", CultureInfo? culture = null)
    {
        if (sensor is null) return "—";
        double v = sensor.Value;
        if (double.IsNaN(v) || double.IsInfinity(v)) return "—";
        var c = culture ?? CultureInfo.CurrentCulture;
        string unit = (sensor.Unit ?? string.Empty).Trim();

        if (unit == "%")
            return v.ToString("0", c) + " %";
        if (unit == "°C" || unit.Equals("C", StringComparison.OrdinalIgnoreCase) || unit.StartsWith("°"))
            return v.ToString("0", c) + "°";
        if (unit.Equals("MHz", StringComparison.OrdinalIgnoreCase))
        {
            if (v >= 1000)
                return (v / 1000.0).ToString("0.0", c) + " " + ghzUnit;
            return v.ToString("0", c) + " MHz";
        }
        if (unit.Equals("GHz", StringComparison.OrdinalIgnoreCase))
            return v.ToString("0.0", c) + " " + ghzUnit;
        if (unit.Equals("V", StringComparison.OrdinalIgnoreCase))
            return v.ToString("0.0##", c) + " V";
        if (unit.Equals("W", StringComparison.OrdinalIgnoreCase) || unit.Equals("Вт", StringComparison.OrdinalIgnoreCase))
            return v.ToString("0.#", c) + " W";
        if (unit.Equals("RPM", StringComparison.OrdinalIgnoreCase))
            return v.ToString("0", c) + " RPM";
        if (unit.Length == 0)
            return v.ToString("0.#", c);
        return v.ToString("0.#", c) + " " + unit;
    }

    // ---------------------------------------------------------------- legacy mapping

    private static bool IsGpuHardware(string hw) =>
        hw.Contains("GPU", StringComparison.OrdinalIgnoreCase)
        || hw.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)
        || hw.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
        || hw.Contains("GeForce", StringComparison.OrdinalIgnoreCase)
        || hw.Contains("Graphics", StringComparison.OrdinalIgnoreCase);

    private static bool IsCpuHardware(string hw, string name) =>
        !IsGpuHardware(hw) && (hw.Contains("CPU", StringComparison.OrdinalIgnoreCase)
                               || hw.Contains("Processor", StringComparison.OrdinalIgnoreCase)
                               || hw.Contains("Core", StringComparison.OrdinalIgnoreCase)
                               || hw.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)
                               || name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase));

    private static bool IsMemHardware(string hw, string name)
    {
        bool isGpu = IsGpuHardware(hw);
        bool isCpu = hw.Contains("CPU", StringComparison.OrdinalIgnoreCase)
                     || hw.Contains("Processor", StringComparison.OrdinalIgnoreCase)
                     || hw.Contains("Ryzen", StringComparison.OrdinalIgnoreCase);
        return !isGpu && !isCpu && (hw.Contains("Memory", StringComparison.OrdinalIgnoreCase)
                                    || hw.Contains("RAM", StringComparison.OrdinalIgnoreCase)
                                    || name.Contains("Memory", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Maps an old fixed metric key to the real sensor it used to read (same classification
    /// as AlertsService/old WidgetWindow): CPU temp (Package/Core Max/Tctl/Tdie, skipping
    /// Distance to TjMax), GPU temp, CPU load (CPU Total), GPU load (GPU Core / D3D 3D),
    /// RAM load, CPU clock.
    /// </summary>
    public static SensorItem? ResolveLegacy(string? key, IReadOnlyList<SensorItem>? items)
    {
        if (items is null || items.Count == 0 || string.IsNullOrWhiteSpace(key)) return null;
        string k = key.Trim().ToLowerInvariant();

        SensorItem? cpuTempPref = null, cpuTempFallback = null, gpuTemp = null;
        SensorItem? cpuLoadPref = null, cpuLoadFallback = null, gpuLoadPref = null, gpuLoadFallback = null;
        SensorItem? ram = null, cpuClock = null;

        foreach (var s in items)
        {
            if (s is null) continue;
            double val = s.Value;
            if (double.IsNaN(val) || double.IsInfinity(val)) continue;
            string hw = s.Hardware ?? string.Empty;
            string name = s.Name ?? string.Empty;
            bool isGpu = IsGpuHardware(hw);
            bool isCpu = IsCpuHardware(hw, name);

            switch (s.Kind)
            {
                case SensorKind.Temperature when val > 0:
                    if (isGpu)
                    {
                        gpuTemp = MaxItem(gpuTemp, s);
                    }
                    else if (isCpu)
                    {
                        if (name.Contains("Distance", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("TjMax", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (name.Contains("Package", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Core Max", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
                            cpuTempPref = MaxItem(cpuTempPref, s);
                        else
                            cpuTempFallback = MaxItem(cpuTempFallback, s);
                    }
                    break;

                case SensorKind.Load when val >= 0 && val <= 100.5:
                    if (isGpu)
                    {
                        if (name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
                            gpuLoadPref = MaxItem(gpuLoadPref, s);
                        else if (name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase))
                            gpuLoadFallback = MaxItem(gpuLoadFallback, s);
                    }
                    else if (isCpu)
                    {
                        if (name.Contains("CPU Total", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                            cpuLoadPref = MaxItem(cpuLoadPref, s);
                        else
                            cpuLoadFallback = MaxItem(cpuLoadFallback, s);
                    }
                    else if (IsMemHardware(hw, name))
                    {
                        ram = MaxItem(ram, s);
                    }
                    break;

                case SensorKind.Clock when val > 0:
                    if (!isGpu && (hw.Contains("CPU", StringComparison.OrdinalIgnoreCase)
                                   || hw.Contains("Processor", StringComparison.OrdinalIgnoreCase)
                                   || hw.Contains("Core", StringComparison.OrdinalIgnoreCase)
                                   || hw.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)))
                        cpuClock = MaxItem(cpuClock, s);
                    break;
            }
        }

        return k switch
        {
            "cputemp" => cpuTempPref ?? cpuTempFallback,
            "gputemp" => gpuTemp,
            "cpuload" => cpuLoadPref ?? cpuLoadFallback,
            "gpuload" => gpuLoadPref ?? gpuLoadFallback,
            "ram" => ram,
            "cpufreq" => cpuClock,
            _ => null
        };
    }

    private static SensorItem? MaxItem(SensorItem? current, SensorItem candidate) =>
        current is null || candidate.Value > current.Value ? candidate : current;

    // ---------------------------------------------------------------- selection normalization

    /// <summary>Splits a CSV selection into trimmed, de-duplicated tokens (max 12, order preserved).</summary>
    public static List<string> ParseTokens(string? csv)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(csv)) return list;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string token = IsLegacyToken(raw) ? raw.ToLowerInvariant() : raw;
            if (!IsValidSensorId(token)) continue;
            if (seen.Add(token) && list.Count < MaxItems) list.Add(token);
        }
        return list;
    }

    /// <summary>
    /// Resolves stored widget items against the current sensor list:
    /// old legacy keys (cputemp/cpuload/...) are mapped to real sensors, unknown legacy keys fall
    /// back to the default 4 sensors (CPU temp/load, GPU temp/load), valid sensor ids are kept,
    /// empty selection becomes the default. Returns a CSV of sensor ids (≤ 12).
    /// </summary>
    public static string ResolveItems(string? csv, IReadOnlyList<SensorItem>? sensors)
    {
        var tokens = ParseTokens(csv);
        bool wasEmpty = tokens.Count == 0;
        if (wasEmpty) tokens = DefaultLegacyTokens.ToList();
        tokens = tokens.Take(MaxItems).ToList();

        if (sensors is null || sensors.Count == 0)
            return string.Join(",", tokens);

        var result = ResolveTokenList(tokens, sensors);
        if (result.Count == 0 && tokens.Any(IsLegacyToken))
            result = ResolveTokenList(DefaultLegacyTokens, sensors);
        if (result.Count == 0)
        {
            // Nothing matched (e.g. unusual hardware): fall back to the first few real sensors.
            foreach (var entry in BuildCatalog(sensors).Take(4))
                result.Add(entry.Id);
        }
        return string.Join(",", result.Take(MaxItems));
    }

    private static List<string> ResolveTokenList(IReadOnlyList<string> tokens, IReadOnlyList<SensorItem> sensors)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in tokens)
        {
            if (IsLegacyToken(token))
            {
                var sensor = ResolveLegacy(token, sensors);
                if (sensor is null) continue;
                string id = IdFor(sensor, sensors);
                if (seen.Add(id) && result.Count < MaxItems) result.Add(id);
            }
            else
            {
                // Canonicalize an existing id to the catalog form when the sensor is present
                // (e.g. "hw|name|Kind" → "hw|name" when the name is unique), otherwise keep it.
                var sensor = FindReading(sensors, token);
                string id = sensor is not null ? IdFor(sensor, sensors) : token;
                if (seen.Add(id) && result.Count < MaxItems) result.Add(id);
            }
        }
        return result;
    }
}
