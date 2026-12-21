using System.Globalization;
using System.Management;
using AIO.St.Core.Models;
using Microsoft.Management.Infrastructure;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("AIO.St.Tests")]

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
    private const string CimNamespace = @"root\Microsoft\Windows\Storage";

    public List<SmartInfo> Collect()
    {
        // Primary: CIM/MI. System.Management's GetRelated on MSFT_PhysicalDisk
        // returns nothing on modern Windows even elevated, while the CIM/MI
        // association (EnumerateAssociatedInstances) works.
        try
        {
            var viaCim = CollectViaCim();
            if (viaCim.Count > 0) return viaCim;
        }
        catch (Exception ex) { Warn("cim collect", ex); }

        // Fallback: legacy System.Management path (association + direct SELECT).
        return CollectViaWmi();
    }

    private List<SmartInfo> CollectViaWmi()
    {
        var result = new List<SmartInfo>();

        try
        {
            var scope = new ManagementScope(Scope);
            try { scope.Connect(); } catch (Exception ex) { Warn("connect", ex); }

            var disks = Query(scope, "SELECT Number, SerialNumber, FriendlyName, Size, Model, HealthStatus, BusType FROM MSFT_Disk");
            // MSFT_StorageReliabilityCounter is a 1:1 linked instance of MSFT_PhysicalDisk:
            // a direct SELECT returns 0 objects on many machines, so the counter is read via
            // the association (GetRelated) from each physical disk. The direct SELECT is kept
            // as an additional fallback for machines where the association is not supported.
            var physicalPairs = QueryPhysicalDisks(scope, "SELECT FriendlyName, MediaType, BusType, Size, HealthStatus, DeviceId, SerialNumber FROM MSFT_PhysicalDisk");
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

            if (physicalPairs.Count > 0)
            {
                for (int i = 0; i < physicalPairs.Count; i++)
                {
                    try
                    {
                        var p = physicalPairs[i].Disk;
                        Dictionary<string, object?>? counter = physicalPairs[i].Counter;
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
                        if (diskNumber == null)
                        {
                            // Last resort: MSFT_PhysicalDisk.DeviceId is often the disk number.
                            var deviceId = Str(p, "DeviceId");
                            int devNum;
                            if (int.TryParse(deviceId, NumberStyles.Integer, CultureInfo.InvariantCulture, out devNum) && devNum >= 0)
                                diskNumber = deviceId;
                        }
                        if (diskNumber == null && counters.Count == physicalPairs.Count && i < counters.Count)
                            diskNumber = Str(counters[i], "DeviceId");

                        // Primary source: counter from the MSFT_PhysicalDisk association.
                        // Fallback: direct SELECT, matched by disk number / DeviceId or by order.
                        if (counter == null && diskNumber != null)
                        {
                            Dictionary<string, object?>? c2;
                            if (counterByDeviceId.TryGetValue(diskNumber, out c2)) counter = c2;
                        }
                        if (counter == null && counters.Count == physicalPairs.Count && i < counters.Count)
                            counter = counters[i];
                        if (counter == null && physicalPairs.Count == 1 && counters.Count == 1)
                            counter = counters[0];

                        result.Add(Build(p, counter, diskNumber));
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
                        var info = Build(d, counter, number.Length > 0 ? number : null);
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

    // ---------------------------------------------------------------- CIM/MI

    /// <summary>
    /// Reads disks and reliability counters through the CIM/MI API
    /// (Microsoft.Management.Infrastructure). Association is followed with
    /// CimSession.EnumerateAssociatedInstances (MI 3.0 has no
    /// QueryAssociatedInstances) across MSFT_PhysicalDiskToStorageReliabilityCounter.
    /// Returns an empty list when CIM fails or yields no disks, so the caller
    /// can fall back to the legacy System.Management path.
    /// </summary>
    private static List<SmartInfo> CollectViaCim()
    {
        var result = new List<SmartInfo>();
        try
        {
            using var session = CimSession.Create("localhost");

            var disks = QueryCim(session,
                "SELECT DeviceId, FriendlyName, BusType, MediaType, Size, HealthStatus FROM MSFT_PhysicalDisk");
            if (disks.Count == 0) return result;

            // Same linking dictionaries as the WMI path: MSFT_Disk.Number <-> serial / friendly name.
            var diskNumberBySerial = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var diskNumberByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in QueryCim(session, "SELECT Number, SerialNumber, FriendlyName FROM MSFT_Disk"))
            {
                var row = CimToRow(d);
                var number = Str(row, "Number");
                if (number.Length == 0) continue;
                var serial = NormalizeSerial(Str(row, "SerialNumber"));
                if (serial.Length > 0 && !diskNumberBySerial.ContainsKey(serial)) diskNumberBySerial[serial] = number;
                var name = Str(row, "FriendlyName");
                if (name.Length > 0 && !diskNumberByName.ContainsKey(name)) diskNumberByName[name] = number;
            }

            for (int i = 0; i < disks.Count; i++)
            {
                try
                {
                    var disk = disks[i];
                    Dictionary<string, object?>? counter = null;
                    try
                    {
                        // Association: MSFT_PhysicalDiskToStorageReliabilityCounter
                        // roles PhysicalDisk -> StorageReliabilityCounter.
                        var associated = session.EnumerateAssociatedInstances(
                            CimNamespace,
                            disk,
                            "MSFT_PhysicalDiskToStorageReliabilityCounter",
                            "MSFT_StorageReliabilityCounter",
                            "PhysicalDisk",
                            "StorageReliabilityCounter");
                        foreach (var related in associated)
                        {
                            if (related == null) continue;
                            var row = CimToRow(related);
                            if (row.Count > 0) { counter = row; break; }
                        }
                    }
                    catch (Exception ex) { Warn("cim related " + i, ex); }

                    var diskRow = CimToRow(disk);
                    var model = Str(diskRow, "FriendlyName");
                    var serial = NormalizeSerial(Str(diskRow, "SerialNumber"));

                    string? diskNumber = null;
                    if (serial.Length > 0 && diskNumberBySerial.TryGetValue(serial, out var bySerial))
                        diskNumber = bySerial;
                    if (diskNumber == null && model.Length > 0 && diskNumberByName.TryGetValue(model, out var byName))
                        diskNumber = byName;
                    if (diskNumber == null)
                    {
                        // MSFT_PhysicalDisk.DeviceId is usually the disk number.
                        var deviceId = Str(diskRow, "DeviceId");
                        if (int.TryParse(deviceId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var devNum) && devNum >= 0)
                            diskNumber = deviceId;
                    }

                    result.Add(Build(diskRow, counter, diskNumber));
                }
                catch (Exception ex) { Warn("cim physical " + i, ex); }
            }
        }
        catch (Exception ex) { Warn("cim", ex); }
        return result;
    }

    private static List<CimInstance> QueryCim(CimSession session, string wql)
    {
        var list = new List<CimInstance>();
        try
        {
            foreach (var instance in session.QueryInstances(CimNamespace, "WQL", wql))
            {
                if (instance != null) list.Add(instance);
            }
        }
        catch (Exception ex) { Warn("cim query", ex); }
        return list;
    }

    private static Dictionary<string, object?> CimToRow(CimInstance instance)
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var prop in instance.CimInstanceProperties)
            {
                try
                {
                    var value = prop.Value;
                    if (value == null || value is string || value.GetType().IsPrimitive || value is DateTime)
                        row[prop.Name] = value;
                }
                catch { }
            }
        }
        catch { }
        return row;
    }

    // ---------------------------------------------------------------- mapping

    internal static SmartInfo Build(Dictionary<string, object?> disk, Dictionary<string, object?>? counter, string? diskNumber = null)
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
            // Wear / Temperature: not reported (null/DBNull/out of range) -> 0.
            long wear;
            if (TryLong(counter, "Wear", out wear))
            {
                if (wear < 0) wear = 0;
                if (wear > 100) wear = 100;
            }
            else wear = 0;
            info.Wear = wear;

            // PowerOnHours / ReadErrors / WriteErrors: not reported -> -1 sentinel.
            long poh;
            info.PowerOnHours = TryLong(counter, "PowerOnHours", out poh) && poh >= 0 ? poh : -1;

            long readErrors;
            info.ReadErrors = TryLong(counter, "ReadErrorsTotal", out readErrors) && readErrors >= 0 ? readErrors : -1;

            long writeErrors;
            info.WriteErrors = TryLong(counter, "WriteErrorsTotal", out writeErrors) && writeErrors >= 0 ? writeErrors : -1;

            long temp;
            if (TryLong(counter, "Temperature", out temp) && temp > -50 && temp < 150) info.TemperatureC = (int)temp;
            else info.TemperatureC = 0;
        }

        // WMI reliability counters are often empty even when elevated
        // (MSFT_StorageReliabilityCounter). For NVMe disks fall back to the
        // direct NVMe health log IOCTL.
        // WMI often gives Wear/Temperature but not PowerOnHours (or vice versa) - run the
        // NVMe health-log fallback whenever any field is still missing.
        if (info.Wear == 0 || info.PowerOnHours <= 0 || info.TemperatureC == 0)
            TryApplyNvmeFallback(info, disk, diskNumber);

        // Last resort for SATA/ATA disks: direct SMART IOCTL when the storage
        // stack still reports no counters.
        if (info.TemperatureC == 0 && info.PowerOnHours <= 0)
            TryApplyAtaFallback(info, diskNumber);

        return info;
    }

    private static void TryApplyAtaFallback(SmartInfo info, string? diskNumber)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(diskNumber)) return;
            if (!int.TryParse(diskNumber.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < 0)
                return;

            var health = AtaSmart.TryRead(number);
            if (health == null) return;

            if (health.TemperatureC > 0) info.TemperatureC = health.TemperatureC;
            info.PowerOnHours = health.PowerOnHours;
            info.Wear = health.Wear;
            info.ReadErrors = health.ReadErrors;
            info.WriteErrors = health.WriteErrors;
            if (!string.IsNullOrEmpty(health.Health)) info.Health = health.Health;
        }
        catch (Exception ex) { Warn("ata", ex); }
    }

    private static void TryApplyNvmeFallback(SmartInfo info, Dictionary<string, object?> disk, string? diskNumber)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(diskNumber)) return;
            int number;
            if (!int.TryParse(diskNumber.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number) || number < 0)
                return;

            var bus = (int)Num(disk, "BusType");
            var model = Str(disk, "FriendlyName");
            if (model.Length == 0) model = Str(disk, "Model");
            bool looksNvme = bus == 17
                || model.IndexOf("nvme", StringComparison.OrdinalIgnoreCase) >= 0
                || info.MediaType.IndexOf("nvme", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!looksNvme) return;

            var health = NvmeSmart.TryRead(number);
            if (health == null) return;

            // Fill only the gaps - never overwrite valid WMI values with NVMe-log ones.
            if (health.TemperatureC > 0 && info.TemperatureC == 0) info.TemperatureC = health.TemperatureC;
            if (health.PowerOnHours > 0) info.PowerOnHours = health.PowerOnHours;
            if (info.Wear == 0) info.Wear = health.Wear;
            if (info.ReadErrors < 0) info.ReadErrors = health.MediaErrors;
            if (info.WriteErrors < 0) info.WriteErrors = 0;
            if (health.CriticalWarning != 0) info.Health = "WARNING";
            else if (string.IsNullOrEmpty(info.Health) || info.Health == "Unknown") info.Health = "OK";
        }
        catch (Exception ex) { Warn("nvme", ex); }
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
            foreach (ManagementObject obj in results)
            {
                try { rows.Add(ToRow(obj)); }
                catch { }
                finally { try { obj.Dispose(); } catch { } }
            }
        }
        catch (Exception ex) { Warn("query", ex); }
        return rows;
    }

    /// <summary>
    /// Reads MSFT_PhysicalDisk objects and, for each one, its associated
    /// MSFT_StorageReliabilityCounter through GetRelated (a direct SELECT on the
    /// counter class can return nothing even when the association works).
    /// The physical disk object must stay alive while the association is queried.
    /// </summary>
    private static List<(Dictionary<string, object?> Disk, Dictionary<string, object?>? Counter)> QueryPhysicalDisks(
        ManagementScope scope, string wql)
    {
        var list = new List<(Dictionary<string, object?>, Dictionary<string, object?>?)>();
        try
        {
            var options = new System.Management.EnumerationOptions { ReturnImmediately = true, Rewindable = false, Timeout = TimeSpan.FromSeconds(20) };
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(wql), options);
            using var results = searcher.Get();
            foreach (ManagementObject disk in results)
            {
                try
                {
                    var row = ToRow(disk);
                    Dictionary<string, object?>? counter = null;
                    try
                    {
                        using var related = disk.GetRelated("MSFT_StorageReliabilityCounter");
                        foreach (ManagementObject rc in related)
                        {
                            try
                            {
                                counter = ToRow(rc);
                            }
                            finally
                            {
                                try { rc.Dispose(); } catch { }
                            }
                            if (counter != null) break;
                        }
                    }
                    catch (Exception ex) { Warn("related", ex); }
                    list.Add((row, counter));
                }
                catch (Exception ex) { Warn("physical", ex); }
                finally { try { disk.Dispose(); } catch { } }
            }
        }
        catch (Exception ex) { Warn("query physical", ex); }
        return list;
    }

    private static Dictionary<string, object?> ToRow(ManagementBaseObject obj)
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
        return row;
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

    /// <summary>Reads an integer property; returns false when the value is missing, null, DBNull or not numeric.</summary>
    private static bool TryLong(Dictionary<string, object?> row, string name, out long result)
    {
        result = 0;
        object? value;
        if (!row.TryGetValue(name, out value) || value == null || value is DBNull) return false;
        try
        {
            if (value is ulong ul)
            {
                if (ul > long.MaxValue / 4) return false;
                result = (long)ul;
                return true;
            }
            result = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            return true;
        }
        catch { return false; }
    }

    private static void Warn(string where, Exception ex)
    {
        try { System.Diagnostics.Debug.WriteLine("[AIO-ST] SmartService " + where + ": " + ex.Message); }
        catch { }
    }
}
