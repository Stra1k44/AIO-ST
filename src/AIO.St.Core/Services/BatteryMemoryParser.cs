using System.Globalization;
using System.Text;
using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

/// <summary>
/// Pure parsing / formatting helpers for battery (Win32_Battery + Win32_PortableBattery)
/// and RAM module (Win32_PhysicalMemory / SMBIOS Type 17) WMI rows. Kept free of WMI so
/// the logic is unit-testable on any machine.
/// </summary>
public static class BatteryMemoryParser
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const string TimingsUnavailable = "тайминги недоступны (нужен SMBus)";

    // ---------------------------------------------------------------- battery

    /// <summary>
    /// Builds <see cref="BatteryInfo"/> from the first Win32_Battery row and the first
    /// Win32_PortableBattery row. Either (or both) may be null; null/empty rows mean no battery.
    /// </summary>
    public static BatteryInfo ParseBattery(
        IReadOnlyDictionary<string, object?>? battery,
        IReadOnlyDictionary<string, object?>? portable)
    {
        var info = new BatteryInfo();
        bool hasBattery = battery != null && battery.Count > 0;
        bool hasPortable = portable != null && portable.Count > 0;
        if (!hasBattery && !hasPortable) return info;

        info.Present = true;

        string name = Str(portable, "Name");
        if (name.Length == 0) name = Str(battery, "Name");
        info.Name = name.Length > 0 ? name : "Батарея";
        info.Manufacturer = Str(portable, "Manufacturer");

        double? charge = NumOrNull(battery, "EstimatedChargeRemaining");
        if (charge.HasValue && charge.Value >= 0 && charge.Value <= 100)
            info.ChargePct = Math.Round(charge.Value, 0);

        double? statusCode = NumOrNull(battery, "BatteryStatus");
        if (statusCode.HasValue)
        {
            info.StatusCode = (int)Math.Round(statusCode.Value);
            info.Status = DecodeBatteryStatus(info.StatusCode);
        }

        double design = Num(portable, "DesignCapacity");
        double full = Num(portable, "FullChargeCapacity");
        if (design > 0) info.DesignCapacity = (long)Math.Round(design);
        if (full > 0) info.FullChargeCapacity = (long)Math.Round(full);
        info.HealthPct = CalculateHealthPct(info.DesignCapacity, info.FullChargeCapacity);

        double voltageMv = Num(battery, "DesignVoltage");
        if (voltageMv > 0) info.Voltage = Math.Round(voltageMv / 1000.0, 2);

        return info;
    }

    /// <summary>
    /// Health % = FullChargeCapacity / DesignCapacity * 100, clamped to 0..100 and rounded
    /// to one decimal. Returns null when either capacity is missing (≤ 0).
    /// Wear % = 100 − Health %.
    /// </summary>
    public static double? CalculateHealthPct(double designCapacity, double fullChargeCapacity)
    {
        if (double.IsNaN(designCapacity) || double.IsNaN(fullChargeCapacity)) return null;
        if (double.IsInfinity(designCapacity) || double.IsInfinity(fullChargeCapacity)) return null;
        if (designCapacity <= 0 || fullChargeCapacity <= 0) return null;

        double pct = fullChargeCapacity / designCapacity * 100.0;
        if (pct > 100.0) pct = 100.0;
        if (pct < 0.0) pct = 0.0;
        return Math.Round(pct, 1);
    }

    public static string DecodeBatteryStatus(int code) => code switch
    {
        1 => "Разряжается",
        2 => "Питание от сети",
        3 => "Полностью заряжена",
        4 => "Низкий заряд",
        5 => "Критический заряд",
        6 => "Заряжается",
        7 => "Заряжается (высокий заряд)",
        8 => "Заряжается (низкий заряд)",
        9 => "Заряжается (критический заряд)",
        10 => "Не определено",
        11 => "Частично заряжена",
        _ => ""
    };

    // ---------------------------------------------------------------- RAM / SPD

    public static RamModuleInfo ParseRamModule(IReadOnlyDictionary<string, object?>? row, int index)
    {
        var module = new RamModuleInfo();
        if (row == null) return module;

        string locator = Str(row, "DeviceLocator");
        if (locator.Length == 0) locator = "BANK" + index.ToString(Inv);
        module.DeviceLocator = locator;
        module.BankLabel = Str(row, "BankLabel");

        double capacity = Num(row, "Capacity");
        module.CapacityGb = capacity > 0 ? Math.Round(capacity / 1073741824.0, 2) : 0;

        module.Speed = (int)Math.Round(Num(row, "Speed"));
        module.ConfiguredClockSpeed = (int)Math.Round(Num(row, "ConfiguredClockSpeed"));
        module.Manufacturer = Str(row, "Manufacturer");
        module.PartNumber = Str(row, "PartNumber");
        module.SerialNumber = Str(row, "SerialNumber");

        module.SmbiosMemoryType = (int)Math.Round(Num(row, "SMBIOSMemoryType"));
        module.MemoryType = DecodeSmbiosMemoryType(module.SmbiosMemoryType);
        module.Timings = "";
        return module;
    }

    /// <summary>Decodes SMBIOS Type 17 MemoryType: 20=DDR, 24=DDR3, 26=DDR4, 34=DDR5.</summary>
    public static string DecodeSmbiosMemoryType(int code) => code switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR3",
        28 => "LPDDR4",
        30 => "LPDDR4X",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => ""
    };

    /// <summary>Legacy single-line module list: "BANK0: 16 GB Kingston 3200; ...".</summary>
    public static string FormatRamModules(IEnumerable<RamModuleInfo>? modules)
    {
        if (modules == null) return "";
        var sb = new StringBuilder();
        foreach (var m in modules)
        {
            if (m == null) continue;
            if (sb.Length > 0) sb.Append("; ");
            sb.Append(m.DeviceLocator).Append(": ").Append(FormatGb(m.CapacityGb)).Append(" GB");
            if (!string.IsNullOrWhiteSpace(m.Manufacturer)) sb.Append(' ').Append(m.Manufacturer.Trim());
            if (m.Speed > 0) sb.Append(' ').Append(m.Speed.ToString(Inv));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Summary line: "Модулей: 2, суммарно 16 ГБ, режим DDR5-5600".
    /// Mode uses decoded SMBIOS type and the running clock (ConfiguredClockSpeed, fallback Speed).
    /// </summary>
    public static string FormatRamSummary(IEnumerable<RamModuleInfo>? modules)
    {
        if (modules == null) return "";
        var list = new List<RamModuleInfo>();
        foreach (var m in modules) if (m != null) list.Add(m);
        if (list.Count == 0) return "";

        double total = 0;
        var types = new List<string>();
        var clocks = new List<int>();
        foreach (var m in list)
        {
            total += m.CapacityGb;
            var type = (m.MemoryType ?? "").Trim();
            if (type.Length > 0 && !types.Contains(type)) types.Add(type);
            int clock = m.ConfiguredClockSpeed > 0 ? m.ConfiguredClockSpeed : m.Speed;
            if (clock > 0 && !clocks.Contains(clock)) clocks.Add(clock);
        }
        clocks.Sort();

        var sb = new StringBuilder();
        sb.Append("Модулей: ").Append(list.Count.ToString(Inv));
        sb.Append(", суммарно ").Append(FormatGb(total)).Append(" ГБ");

        string mode = "";
        if (types.Count > 0 && clocks.Count > 0)
            mode = string.Join("/", types) + "-" + string.Join("/", clocks.ConvertAll(c => c.ToString(Inv)));
        else if (clocks.Count > 0)
            mode = string.Join("/", clocks.ConvertAll(c => c.ToString(Inv))) + " МГц";
        else if (types.Count > 0)
            mode = string.Join("/", types);

        if (mode.Length > 0) sb.Append(", режим ").Append(mode);
        return sb.ToString();
    }

    public static string FormatGb(double gb)
    {
        if (double.IsNaN(gb) || double.IsInfinity(gb) || gb <= 0) return "0";
        double rounded = Math.Round(gb, 1);
        if (Math.Abs(rounded - Math.Round(rounded)) < 0.05)
            return Math.Round(rounded).ToString("0", Inv);
        return rounded.ToString("0.#", Inv);
    }

    // ---------------------------------------------------------------- row helpers

    private static object? Get(IReadOnlyDictionary<string, object?>? row, string key)
    {
        if (row == null) return null;
        if (row.TryGetValue(key, out var value)) return value;
        foreach (var kv in row)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        }
        return null;
    }

    private static string Str(IReadOnlyDictionary<string, object?>? row, string key)
    {
        var value = Get(row, key);
        if (value == null) return "";
        try
        {
            return (value as string ?? Convert.ToString(value, Inv) ?? "").Trim();
        }
        catch { return ""; }
    }

    private static double Num(IReadOnlyDictionary<string, object?>? row, string key)
    {
        var value = NumOrNull(row, key);
        return value.HasValue ? value.Value : 0;
    }

    private static double? NumOrNull(IReadOnlyDictionary<string, object?>? row, string key)
    {
        var value = Get(row, key);
        if (value == null) return null;
        try
        {
            double d = Convert.ToDouble(value, Inv);
            if (double.IsNaN(d) || double.IsInfinity(d)) return null;
            return d;
        }
        catch { return null; }
    }
}
