using System.Globalization;
using System.Management;
using System.Text;
using AIO.St.Core.Models;

#pragma warning disable CA1416 // WMI is Windows-only by design

namespace AIO.St.Core.Services;

/// <summary>
/// Collects static hardware information through WMI (root\CIMV2).
/// Every query is isolated: a failing class never breaks the whole collection.
/// </summary>
public sealed class HardwareCollector : IHardwareCollector
{
    private const string Scope = @"root\CIMV2";

    public HardwareInfo Collect()
    {
        var info = new HardwareInfo();

        try { info.HostName = Environment.MachineName ?? ""; } catch { }

        CollectBaseBoard(info);
        CollectBios(info);
        CollectCpu(info);
        CollectMemory(info);
        CollectDisks(info);
        CollectGpus(info);
        CollectOs(info);
        CollectPnp(info);
        CollectDrivers(info);
        CollectBattery(info);

        return info;
    }

    // ---------------------------------------------------------------- sections

    private static void CollectBaseBoard(HardwareInfo info)
    {
        try
        {
            foreach (var row in Query("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
            {
                info.BoardManufacturer = Str(row, "Manufacturer");
                info.BoardProduct = Str(row, "Product");
                break;
            }
        }
        catch (Exception ex) { Warn("Win32_BaseBoard", ex); }
    }

    private static void CollectBios(HardwareInfo info)
    {
        try
        {
            foreach (var row in Query("SELECT SMBIOSBIOSVersion, Version, ReleaseDate FROM Win32_BIOS"))
            {
                var version = Str(row, "SMBIOSBIOSVersion");
                if (version.Length == 0) version = Str(row, "Version");
                info.BiosVersion = version;
                info.BiosDate = FormatWmiDate(Str(row, "ReleaseDate"));
                break;
            }
        }
        catch (Exception ex) { Warn("Win32_BIOS", ex); }
    }

    private static void CollectCpu(HardwareInfo info)
    {
        try
        {
            int cores = 0, threads = 0;
            string name = "";
            foreach (var row in Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
            {
                if (name.Length == 0) name = Collapse(Str(row, "Name"));
                cores += (int)Num(row, "NumberOfCores");
                threads += (int)Num(row, "NumberOfLogicalProcessors");
            }
            info.CpuName = name;
            info.CpuCores = cores;
            info.CpuThreads = threads > 0 ? threads : cores;
        }
        catch (Exception ex) { Warn("Win32_Processor", ex); }
    }

    private static void CollectMemory(HardwareInfo info)
    {
        double totalGb = 0;
        try
        {
            var modules = new List<RamModuleInfo>();
            int index = 0;
            foreach (var row in Query(
                "SELECT DeviceLocator, BankLabel, Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, SerialNumber, SMBIOSMemoryType FROM Win32_PhysicalMemory"))
            {
                var module = BatteryMemoryParser.ParseRamModule(row, index);
                modules.Add(module);
                totalGb += module.CapacityGb;
                index++;
            }

            if (modules.Count > 0)
            {
                info.RamModuleList = modules;
                info.RamModules = BatteryMemoryParser.FormatRamModules(modules);
                info.RamSummary = BatteryMemoryParser.FormatRamSummary(modules);
            }
        }
        catch (Exception ex) { Warn("Win32_PhysicalMemory", ex); }

        // Fallback: total visible memory from the OS when module data is unavailable.
        if (totalGb <= 0)
        {
            try
            {
                foreach (var row in Query("SELECT TotalVisibleMemorySize FROM Win32_OperatingSystem"))
                {
                    double kb = Num(row, "TotalVisibleMemorySize");
                    if (kb > 0) totalGb = kb / 1048576.0;
                    break;
                }
            }
            catch (Exception ex) { Warn("Win32_OperatingSystem(memory)", ex); }
        }

        info.RamTotalGb = Math.Round(totalGb, 2);
    }

    private static void CollectBattery(HardwareInfo info)
    {
        Dictionary<string, object?>? battery = null;
        Dictionary<string, object?>? portable = null;

        try
        {
            foreach (var row in Query("SELECT Name, DeviceID, EstimatedChargeRemaining, BatteryStatus, DesignVoltage FROM Win32_Battery"))
            {
                battery = row;
                break;
            }
        }
        catch (Exception ex) { Warn("Win32_Battery", ex); }

        try
        {
            foreach (var row in Query("SELECT DesignCapacity, FullChargeCapacity, Manufacturer, Name, DeviceID FROM Win32_PortableBattery"))
            {
                portable = row;
                break;
            }
        }
        catch (Exception ex) { Warn("Win32_PortableBattery", ex); }

        try { info.BatteryInfo = BatteryMemoryParser.ParseBattery(battery, portable); }
        catch (Exception ex)
        {
            Warn("Battery", ex);
            info.BatteryInfo = new BatteryInfo();
        }

        // Win32_PortableBattery is often empty (or reports zero capacities): fall back to
        // BATTERY_INFORMATION IOCTL, root\WMI BatteryFullChargedCapacity and finally
        // powercfg /batteryreport HTML. On desktops without a battery every source is skipped/empty.
        try
        {
            var b = info.BatteryInfo ?? new BatteryInfo();
            bool needsCapacity = b.DesignCapacity <= 0 || b.FullChargeCapacity <= 0;
            if (b.Present && (needsCapacity || b.CycleCount <= 0))
            {
                var fallback = BatteryFallback.Query(allowPowerCfg: needsCapacity);
                BatteryFallback.Apply(b, fallback);
            }
            else if (!b.Present)
            {
                // Win32_Battery may be empty while the battery device still answers IOCTL.
                var probe = BatteryFallback.QueryBatteryDevices();
                if (probe.HasAny)
                    BatteryFallback.Apply(b, BatteryFallback.Query(allowPowerCfg: true));
            }
            info.BatteryInfo = b;
        }
        catch (Exception ex) { Warn("BatteryFallback", ex); }
    }

    private static void CollectDisks(HardwareInfo info)
    {
        try
        {
            var sb = new StringBuilder();
            foreach (var row in Query("SELECT Model, InterfaceType, Size FROM Win32_DiskDrive"))
            {
                var model = Collapse(Str(row, "Model"));
                var iface = Str(row, "InterfaceType");
                long size = (long)Num(row, "Size");
                double gb = size > 0 ? Math.Round(size / 1073741824.0) : 0;

                var part = new StringBuilder();
                if (model.Length == 0) part.Append("Disk");
                else part.Append(model);

                var details = new List<string>();
                if (iface.Length > 0) details.Add(iface);
                if (gb > 0) details.Add(gb.ToString("0", CultureInfo.InvariantCulture) + " GB");
                if (details.Count > 0) part.Append(" (").Append(string.Join(", ", details)).Append(')');

                if (sb.Length > 0) sb.Append("; ");
                sb.Append(part);
            }
            info.Disks = sb.ToString();
        }
        catch (Exception ex) { Warn("Win32_DiskDrive", ex); }
    }

    private static void CollectGpus(HardwareInfo info)
    {
        try
        {
            var sb = new StringBuilder();
            foreach (var row in Query("SELECT Name, DriverVersion FROM Win32_VideoController"))
            {
                var name = Collapse(Str(row, "Name"));
                if (name.Length == 0) continue;
                var driver = Str(row, "DriverVersion");

                if (sb.Length > 0) sb.Append("; ");
                sb.Append(name);
                if (driver.Length > 0) sb.Append(" (driver ").Append(driver).Append(')');
            }
            info.Gpus = sb.ToString();
        }
        catch (Exception ex) { Warn("Win32_VideoController", ex); }
    }

    private static void CollectOs(HardwareInfo info)
    {
        try
        {
            foreach (var row in Query("SELECT Caption, BuildNumber, Version FROM Win32_OperatingSystem"))
            {
                info.OsCaption = Collapse(Str(row, "Caption"));
                var build = Str(row, "BuildNumber");
                if (build.Length == 0) build = Str(row, "Version");
                info.OsBuild = build;
                break;
            }
        }
        catch (Exception ex) { Warn("Win32_OperatingSystem", ex); }
    }

    private static readonly HashSet<string> SignificantPnpClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Display", "Net", "MEDIA", "HDC", "USB", "SCSIAdapter", "System",
        "Battery", "Bluetooth", "Monitor", "Keyboard", "Mouse", "Firmware", "HIDClass"
    };

    private const int MaxDevices = 60;

    private static void CollectPnp(HardwareInfo info)
    {
        try
        {
            var devices = new List<(string Cls, string Name, string Status)>();
            var problems = new List<(string Cls, string Name, int Code)>();
            var seenDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenProblems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in Query("SELECT Name, PNPClass, Status, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE PNPClass IS NOT NULL"))
            {
                var cls = Str(row, "PNPClass");
                var name = Collapse(Str(row, "Name"));
                if (cls.Length == 0 || name.Length == 0) continue;

                int code = (int)Num(row, "ConfigManagerErrorCode");
                if (code != 0)
                {
                    string pkey = cls + "|" + name + "|" + code;
                    if (seenProblems.Add(pkey))
                        problems.Add((cls, name, code));
                }

                if (!SignificantPnpClasses.Contains(cls)) continue;
                if (devices.Count >= MaxDevices) continue;

                var status = Str(row, "Status");
                if (status.Length == 0) status = code != 0 ? "Error " + code : "Unknown";

                string key = cls + "|" + name + "|" + status;
                if (!seenDevices.Add(key)) continue;
                devices.Add((cls, name, status));
            }

            devices.Sort((a, b) =>
            {
                int c = string.Compare(a.Cls, b.Cls, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            problems.Sort((a, b) =>
            {
                int c = string.Compare(a.Cls, b.Cls, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            info.Devices = string.Join("; ", devices.ConvertAll(d => d.Cls + " | " + d.Name + " | " + d.Status));
            info.ProblemDevices = string.Join("; ", problems.ConvertAll(p => p.Cls + " | " + p.Name + " | " + p.Code.ToString(CultureInfo.InvariantCulture)));
        }
        catch (Exception ex) { Warn("Win32_PnPEntity", ex); }
    }

    private const int MaxDrivers = 60;

    private static void CollectDrivers(HardwareInfo info)
    {
        try
        {
            var drivers = new List<(string Name, string Version, string Provider, string Date)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in Query("SELECT DeviceName, DriverVersion, DriverProviderName, DriverDate FROM Win32_PnPSignedDriver"))
            {
                var name = Collapse(Str(row, "DeviceName"));
                if (name.Length == 0) continue;

                var version = Str(row, "DriverVersion");
                var provider = Collapse(Str(row, "DriverProviderName"));
                if (provider.Length == 0) provider = Collapse(Str(row, "DriverProvider"));
                var date = FormatDriverDate(Str(row, "DriverDate"));

                string key = name + "|" + version + "|" + provider + "|" + date;
                if (!seen.Add(key)) continue;

                drivers.Add((name, version, provider, date));
                if (drivers.Count >= MaxDrivers * 4) break; // bound memory before sorting
            }

            drivers.Sort((a, b) =>
            {
                int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                c = string.Compare(a.Version, b.Version, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.Compare(a.Provider, b.Provider, StringComparison.OrdinalIgnoreCase);
            });

            if (drivers.Count > MaxDrivers)
                drivers.RemoveRange(MaxDrivers, drivers.Count - MaxDrivers);

            info.Drivers = string.Join("; ", drivers.ConvertAll(d =>
                d.Name + " | " + d.Version + " | " + d.Provider + " | " + d.Date));
        }
        catch (Exception ex) { Warn("Win32_PnPSignedDriver", ex); }
    }

    private static string FormatDriverDate(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        // Win32_PnPSignedDriver.DriverDate may be a WMI datetime string or a real DateTime.
        var formatted = FormatWmiDate(raw);
        if (formatted.Length == 10 && formatted[4] == '-' && formatted[7] == '-') return formatted;
        try
        {
            DateTime dt;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch { }
        return formatted.Length > 10 && formatted[4] == '-' && formatted[7] == '-' ? formatted.Substring(0, 10) : "";
    }

    // ---------------------------------------------------------------- WMI helpers

    private static List<Dictionary<string, object?>> Query(string wql)
    {
        var rows = new List<Dictionary<string, object?>>();
        var options = new System.Management.EnumerationOptions { ReturnImmediately = true, Rewindable = false, Timeout = TimeSpan.FromSeconds(20) };
        var scope = new ManagementScope(Scope);
        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(wql), options);
        using var results = searcher.Get();
        foreach (var obj in results)
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var prop in obj.Properties)
                {
                    try { row[prop.Name] = prop.Value; } catch { }
                }
            }
            catch { }
            rows.Add(row);
            if (obj is IDisposable d) { try { d.Dispose(); } catch { } }
        }
        return rows;
    }

    private static string Str(Dictionary<string, object?> row, string name)
    {
        object? value;
        if (!row.TryGetValue(name, out value) || value == null) return "";
        try
        {
            var s = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            return s.Trim();
        }
        catch { return ""; }
    }

    private static double Num(Dictionary<string, object?> row, string name)
    {
        object? value;
        if (!row.TryGetValue(name, out value) || value == null) return 0;
        try { return Convert.ToDouble(value, CultureInfo.InvariantCulture); }
        catch { return 0; }
    }

    private static string Collapse(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        bool prevSpace = false;
        foreach (char c in s.Trim())
        {
            bool isSpace = char.IsWhiteSpace(c);
            if (isSpace)
            {
                if (!prevSpace) sb.Append(' ');
            }
            else sb.Append(c);
            prevSpace = isSpace;
        }
        return sb.ToString();
    }

    private static string FormatGb(double gb)
    {
        if (gb <= 0) return "0";
        double rounded = Math.Round(gb, 1);
        if (Math.Abs(rounded - Math.Round(rounded)) < 0.05)
            return Math.Round(rounded).ToString("0", CultureInfo.InvariantCulture);
        return rounded.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private static string FormatWmiDate(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        // WMI datetime: yyyyMMddHHmmss.ffffff+UUU
        try
        {
            if (raw.Length >= 8)
            {
                var datePart = raw.Substring(0, 8);
                DateTime dt;
                if (DateTime.TryParseExact(datePart, "yyyyMMdd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out dt))
                    return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }
        catch { }
        return raw;
    }

    private static void Warn(string source, Exception ex)
    {
        try { System.Diagnostics.Debug.WriteLine("[AIO-ST] HardwareCollector " + source + ": " + ex.Message); }
        catch { }
    }
}
