using System.Globalization;
using System.Management;
using AIO.St.Core.Models;

#pragma warning disable CA1416 // Windows Storage WMI provider is Windows-only by design

namespace AIO.St.Core.Services;

/// <summary>
/// SMART / reliability data via the Windows Storage WMI provider
/// (root\Microsoft\Windows\Storage): MSFT_PhysicalDisk, MSFT_Disk and
/// MSFT_StorageReliabilityCounter. Reliability counters usually require
/// elevation; when unavailable the basic disk data is still returned.
/// </summary>
public sealed class SmartService : ISmartService
{
    private const string Scope = @"root\Microsoft\Windows\Storage";

    public List<SmartInfo> Collect()
    {
        var result = new List<SmartInfo>();

        try
        {
            var scope = new ManagementScope(Scope);
            try { scope.Connect(); } catch (Exception ex) { Warn("connect", ex); }

            var disks = Query(scope, "SELECT Number, SerialNumber, FriendlyName, Size, Model, HealthStatus, BusType FROM MSFT_Disk");
            var physical = Query(scope, "SELECT FriendlyName, MediaType, BusType, Size, HealthStatus, DeviceId, SerialNumber FROM MSFT_PhysicalDisk");
            var counters = Query(scope, "SELECT DeviceId, Wear, PowerOnHours, ReadErrorsTotal, WriteErrorsTotal, Temperature FROM MSFT_StorageReliabilityCounter");

            // Maps used to associate the three WMI classes.
            var diskNumberBySerial = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var diskNumberByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in disks)
            {
                var number = Str(d, "Number");
                if (number.Length == 0) continue;
                var serial = NormalizeSerial(Str(d, "SerialNumber"));
                if (serial.Length > 0 && !diskNumberBySerial.ContainsKey(serial)) diskNumberBySerial[serial] = number;
                var name = Str(d, "FriendlyName");
                if (name.Length > 0 && !diskNumberByName.ContainsKey(name)) diskNumberByName[name] = number;
            }

            var counterByDeviceId = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in counters)
            {
                var id = Str(c, "DeviceId");
                if (id.Length == 0) continue;
                if (!counterByDeviceId.ContainsKey(id)) counterByDeviceId[id] = c;
            }

            if (physical.Count > 0)
            {
                for (int i = 0; i < physical.Count; i++)
                {
                    try
                    {
                        var p = physical[i];
                        var model = Str(p, "FriendlyName");
                        var serial = NormalizeSerial(Str(p, "SerialNumber"));

                        string? diskNumber = null;
                        if (serial.Length > 0)
                        {
                            string? n;
                            if (diskNumberBySerial.TryGetValue(serial, out n)) diskNumber = n;
                        }
                        if (diskNumber == null && model.Length > 0)
                        {
                            string? n;
                            if (diskNumberByName.TryGetValue(model, out n)) diskNumber = n;
                        }
                        if (diskNumber == null && counters.Count == physical.Count && i < counters.Count)
                            diskNumber = Str(counters[i], "DeviceId");

                        Dictionary<string, object?>? counter = null;
                        if (diskNumber != null)
                        {
                            Dictionary<string, object?>? c2;
                            if (counterByDeviceId.TryGetValue(diskNumber, out c2)) counter = c2;
                        }
                        if (counter == null && counters.Count == physical.Count && i < counters.Count)
                            counter = counters[i];
                        if (counter == null && physical.Count == 1 && counters.Count == 1)
                            counter = counters[0];

                        result.Add(Build(p, counter));
                    }
                    catch (Exception ex) { Warn("physical " + i, ex); }
                }
            }
            else if (disks.Count > 0)
            {
                // Fallback: physical disk class unavailable -> report what MSFT_Disk gives us.
                foreach (var d in disks)
                {
                    try
                    {
                        var number = Str(d, "Number");
                        Dictionary<string, object?>? counter = null;
                        if (number.Length > 0)
                        {
                            Dictionary<string, object?>? c2;
                            if (counterByDeviceId.TryGetValue(number, out c2)) counter = c2;
                        }
                        var info = Build(d, counter);
                        var model = Str(d, "Model");
                        if (model.Length > 0) info.Model = model;
                        result.Add(info);
                    }
                    catch (Exception ex) { Warn("disk", ex); }
                }
            }
        }
        catch (Exception ex) { Warn("Collect", ex); }

        return result;
    }

    // ---------------------------------------------------------------- mapping

    private static SmartInfo Build(Dictionary<string, object?> disk, Dictionary<string, object?>? counter)
    {
        var model = Str(disk, "FriendlyName");
        if (model.Length == 0) model = Str(disk, "Model");

        var media = MediaTypeName(Num(disk, "MediaType"));
        if (media.Length == 0 || media == "Unspecified" || media == "SCSI")
        {
            // WMI often reports MediaType=Unspecified for NVMe/SATA drives;
            // MSFT_PhysicalDisk.BusType still tells us the interface type.
            var bus = BusTypeName(Num(disk, "BusType"));
            if (bus.Length > 0) media = bus;
            else if (model.IndexOf("NVMe", StringComparison.OrdinalIgnoreCase) >= 0) media = "NVMe";
        }

        var info = new SmartInfo
        {
            Model = model,
            MediaType = media,
            SizeGb = SizeToGb(Num(disk, "Size")),
            Health = HealthName(Num(disk, "HealthStatus"))
        };

        if (counter != null)
        {
            info.Wear = ToLong(counter, "Wear");
            info.PowerOnHours = ToLong(counter, "PowerOnHours");
            info.ReadErrors = ToLong(counter, "ReadErrorsTotal");
            info.WriteErrors = ToLong(counter, "WriteErrorsTotal");

            long temp = ToLong(counter, "Temperature");
            if (temp > -50 && temp < 150) info.TemperatureC = (int)temp;
            else info.TemperatureC = 0;

            if (info.Wear < 0) info.Wear = 0;
            if (info.Wear > 100) info.Wear = 100;
            if (info.PowerOnHours < 0) info.PowerOnHours = 0;
            if (info.ReadErrors < 0) info.ReadErrors = 0;
            if (info.WriteErrors < 0) info.WriteErrors = 0;
        }

        return info;
    }

    private static string BusTypeName(double value)
    {
        switch ((int)value)
        {
            case 17: return "NVMe";
            case 11: return "SATA";
            case 7: return "USB";
            default: return "";
        }
    }

    private static string MediaTypeName(double value)
    {
        switch ((int)value)
        {
            case 3: return "HDD";
            case 4: return "SSD";
            case 5: return "SCM";
            default: return "Unspecified";
        }
    }

    private static string HealthName(double value)
    {
        switch ((int)value)
        {
            case 0: return "OK";
            case 1: return "Warning";
            case 2: return "Unhealthy";
            default: return "Unknown";
        }
    }

    private static long SizeToGb(double bytes)
    {
        if (bytes <= 0 || double.IsNaN(bytes) || double.IsInfinity(bytes)) return 0;
        return (long)Math.Round(bytes / 1073741824.0);
    }

    private static string NormalizeSerial(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (!char.IsWhiteSpace(c)) sb.Append(char.ToUpperInvariant(c));
        }
        var result = sb.ToString();
        if (result == "NONE" || result == "0" || result == "0000000000000000") return "";
        return result;
    }

    // ---------------------------------------------------------------- WMI helpers

    private static List<Dictionary<string, object?>> Query(ManagementScope scope, string wql)
    {
        var rows = new List<Dictionary<string, object?>>();
        try
        {
            var options = new System.Management.EnumerationOptions { ReturnImmediately = true, Rewindable = false, Timeout = TimeSpan.FromSeconds(20) };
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
        }
        catch (Exception ex) { Warn("query", ex); }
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

    private static long ToLong(Dictionary<string, object?> row, string name)
    {
        object? value;
        if (!row.TryGetValue(name, out value) || value == null) return 0;
        try
        {
            if (value is ulong ul) return ul > long.MaxValue / 4 ? 0 : (long)ul;
            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        catch { return 0; }
    }

    private static void Warn(string where, Exception ex)
    {
        try { System.Diagnostics.Debug.WriteLine("[AIO-ST] SmartService " + where + ": " + ex.Message); }
        catch { }
    }
}
