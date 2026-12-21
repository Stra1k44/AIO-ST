using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using AIO.St.Core.Models;
using Microsoft.Win32.SafeHandles;

namespace AIO.St.Core.Services;

/// <summary>Battery capacities (mWh; 0 = unknown) and cycle count (0 = unknown).</summary>
public readonly record struct BatteryCapacityData(long DesignCapacity, long FullChargeCapacity, int CycleCount)
{
    public bool HasAny => DesignCapacity > 0 || FullChargeCapacity > 0 || CycleCount > 0;

    /// <summary>Keeps already known values, fills the missing ones from <paramref name="other"/>.</summary>
    public BatteryCapacityData Merge(BatteryCapacityData other) => new(
        DesignCapacity > 0 ? DesignCapacity : other.DesignCapacity,
        FullChargeCapacity > 0 ? FullChargeCapacity : other.FullChargeCapacity,
        CycleCount > 0 ? CycleCount : other.CycleCount);
}

/// <summary>
/// Fallbacks for battery capacity when Win32_PortableBattery is empty:
/// IOCTL_BATTERY_QUERY_INFORMATION (DesignedCapacity / FullChargedCapacity / CycleCount),
/// root\WMI BatteryFullChargedCapacity (full charge only) and, as the last resort,
/// parsing the HTML produced by <c>powercfg /batteryreport</c>.
/// </summary>
public static class BatteryFallback
{
    // ---------------------------------------------------------------- powercfg HTML parser

    private const string DesignLabel =
        @"(?:DESIGN\s+CAPACITY|ПРОЕКТНАЯ\s+[ЁЕ]МКОСТЬ|РАСЧ[ЕЁ]ТНАЯ\s+[ЁЕ]МКОСТЬ)";

    private const string FullLabel =
        @"(?:FULL\s+CHARGE\s+CAPACITY|ПОЛНАЯ\s+[ЁЕ]МКОСТЬ\s+ЗАРЯДА)";

    private const string CycleLabel =
        @"(?:CYCLE\s+COUNT|ЧИСЛО\s+ЦИКЛОВ|КОЛИЧЕСТВО\s+ЦИКЛОВ)";

    private const string CapacityUnit = @"(?:mWh|мВт[·.\s]?ч|Wh|Вт[·.\s]?ч)";

    private static readonly Regex HtmlBlock = new(
        @"<(script|style)[^>]*>.*?</\1>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlTag = new(
        @"<[^>]+>",
        RegexOptions.CultureInvariant);

    private static readonly Regex Whitespace = new(
        @"[\s\u00A0]+",
        RegexOptions.CultureInvariant);

    private static readonly Regex DesignRegex = new(
        DesignLabel + @"\s*[:\-]?\s*([0-9][0-9\s,\.\u00A0]*?)\s*" + CapacityUnit,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex FullRegex = new(
        FullLabel + @"\s*[:\-]?\s*([0-9][0-9\s,\.\u00A0]*?)\s*" + CapacityUnit,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex CycleRegex = new(
        CycleLabel + @"\s*[:\-]?\s*([0-9][0-9\s,\u00A0]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Extracts DESIGN CAPACITY / FULL CHARGE CAPACITY (mWh) and CYCLE COUNT from a
    /// powercfg /batteryreport HTML file. Returns zeros when nothing is found (desktop / no battery).
    /// </summary>
    public static BatteryCapacityData ParseBatteryReportHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return default;

        string text;
        try
        {
            text = HtmlBlock.Replace(html, " ");
            text = HtmlTag.Replace(text, " ");
            text = System.Net.WebUtility.HtmlDecode(text) ?? text;
            text = Whitespace.Replace(text, " ");
        }
        catch
        {
            return default;
        }

        long design = ExtractCapacity(DesignRegex, text);
        long full = ExtractCapacity(FullRegex, text);
        int cycles = ExtractCycles(CycleRegex, text);
        return new BatteryCapacityData(design, full, cycles);
    }

    private static long ExtractCapacity(Regex regex, string text)
    {
        try
        {
            var m = regex.Match(text);
            if (!m.Success || m.Groups.Count < 2) return 0;
            return ParseDigits(m.Groups[1].Value);
        }
        catch { return 0; }
    }

    private static int ExtractCycles(Regex regex, string text)
    {
        try
        {
            var m = regex.Match(text);
            if (!m.Success || m.Groups.Count < 2) return 0;
            long value = ParseDigits(m.Groups[1].Value);
            return value > 0 && value <= int.MaxValue ? (int)value : 0;
        }
        catch { return 0; }
    }

    private static long ParseDigits(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (char.IsDigit(c)) sb.Append(c);
        }
        if (sb.Length == 0) return 0;
        return long.TryParse(sb.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : 0;
    }

    // ---------------------------------------------------------------- merging / applying

    /// <summary>Fills missing fields of <paramref name="info"/> and recomputes HealthPct.</summary>
    public static void Apply(BatteryInfo info, BatteryCapacityData data)
    {
        if (info == null) return;

        if (data.DesignCapacity > 0) info.DesignCapacity = data.DesignCapacity;
        if (data.FullChargeCapacity > 0) info.FullChargeCapacity = data.FullChargeCapacity;
        if (data.CycleCount > 0) info.CycleCount = data.CycleCount;

        if (info.DesignCapacity > 0 || info.FullChargeCapacity > 0)
        {
            var health = BatteryMemoryParser.CalculateHealthPct(info.DesignCapacity, info.FullChargeCapacity);
            if (health.HasValue) info.HealthPct = health;
        }

        if (!info.Present && (info.DesignCapacity > 0 || info.FullChargeCapacity > 0))
        {
            info.Present = true;
            if (string.IsNullOrWhiteSpace(info.Name)) info.Name = "Батарея";
        }
    }

    // ---------------------------------------------------------------- native / WMI / powercfg

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x00000080;
    private const uint IoctlBatteryQueryTag = 0x294040;
    private const uint IoctlBatteryQueryInformation = 0x294044;
    private const int MaxBatteryDevices = 16;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        byte[]? lpInBuffer,
        int nInBufferSize,
        byte[]? lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    /// <summary>
    /// Reads BATTERY_INFORMATION (DesignedCapacity, FullChargedCapacity, CycleCount) from
    /// \\.\BatteryN / \\?\BatteryN devices through IOCTL_BATTERY_QUERY_INFORMATION.
    /// Returns zeros when no battery device answers (desktop, no access, no driver).
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static BatteryCapacityData QueryBatteryDevices()
    {
        long design = 0, full = 0;
        int cycles = 0;

        for (int i = 0; i < MaxBatteryDevices; i++)
        {
            string suffix = i.ToString(CultureInfo.InvariantCulture);
            if (TryQueryBatteryDevice(@"\\?\Battery" + suffix, out var data)
                || TryQueryBatteryDevice(@"\\.\Battery" + suffix, out data))
            {
                if (data.DesignCapacity > design) design = data.DesignCapacity;
                if (data.FullChargeCapacity > full) full = data.FullChargeCapacity;
                if (data.CycleCount > cycles) cycles = data.CycleCount;
                if (design > 0 && full > 0) break;
            }
        }

        return new BatteryCapacityData(design, full, cycles);
    }

    private static bool TryQueryBatteryDevice(string path, out BatteryCapacityData data)
    {
        data = default;
        try
        {
            using var handle = OpenBatteryDevice(path);
            if (handle == null || handle.IsInvalid) return false;

            var tagIn = new byte[4];
            var tagOut = new byte[4];
            if (!DeviceIoControl(handle, IoctlBatteryQueryTag, tagIn, tagIn.Length,
                    tagOut, tagOut.Length, out int tagReturned, IntPtr.Zero)
                || tagReturned < 4)
                return false;

            uint tag = BitConverter.ToUInt32(tagOut, 0);
            var query = new byte[12];
            BitConverter.GetBytes(tag).CopyTo(query, 0);
            // query[4..8] = BATTERY_QUERY_INFORMATION_LEVEL.BatteryInformation (0)
            // query[8..12] = AtRate (0)

            var info = new byte[32];
            if (!DeviceIoControl(handle, IoctlBatteryQueryInformation, query, query.Length,
                    info, info.Length, out int infoReturned, IntPtr.Zero)
                || infoReturned < 32)
                return false;

            // BATTERY_INFORMATION layout: Capabilities(4) Technology(1) Reserved(3)
            // DesignedCapacity(4) FullChargedCapacity(4) DefaultAlert1(4) DefaultAlert2(4)
            // CriticalBias(4) CycleCount(4).
            uint design = BitConverter.ToUInt32(info, 8);
            uint full = BitConverter.ToUInt32(info, 12);
            uint cycles = BitConverter.ToUInt32(info, 28);

            data = new BatteryCapacityData(design, full, cycles <= int.MaxValue ? (int)cycles : 0);
            return data.HasAny;
        }
        catch
        {
            return false;
        }
    }

    private static SafeFileHandle? OpenBatteryDevice(string path)
    {
        var handle = CreateFile(path, GenericRead | GenericWrite, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, FileAttributeNormal, IntPtr.Zero);
        if (handle != null && !handle.IsInvalid) return handle;

        try { handle?.Dispose(); } catch { }

        handle = CreateFile(path, GenericRead, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, FileAttributeNormal, IntPtr.Zero);
        if (handle == null || handle.IsInvalid)
        {
            try { handle?.Dispose(); } catch { }
            return null;
        }
        return handle;
    }

    /// <summary>root\WMI BatteryFullChargedCapacity — full charge capacity only (mWh).</summary>
    [SupportedOSPlatform("windows")]
    public static BatteryCapacityData QueryFullChargeWmi()
    {
        long full = 0;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity");
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
            {
                try
                {
                    object? value = mo["FullChargedCapacity"];
                    if (value == null) continue;
                    long v = Convert.ToInt64(value, CultureInfo.InvariantCulture);
                    if (v > full) full = v;
                }
                catch { }
                finally
                {
                    try { mo.Dispose(); } catch { }
                }
            }
        }
        catch { }

        return new BatteryCapacityData(0, full, 0);
    }

    /// <summary>Runs powercfg /batteryreport into a temp HTML file and parses capacities from it.</summary>
    [SupportedOSPlatform("windows")]
    public static BatteryCapacityData QueryPowerCfgReport()
    {
        string temp = Path.Combine(Path.GetTempPath(),
            "aio-st-battery-" + Guid.NewGuid().ToString("N") + ".html");
        try
        {
            var psi = new ProcessStartInfo("powercfg", "/batteryreport /output \"" + temp + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var process = Process.Start(psi);
            if (process == null) return default;

            if (!process.WaitForExit(15000))
            {
                try { process.Kill(true); } catch { }
                return default;
            }
            try { process.StandardOutput.ReadToEnd(); } catch { }
            try { process.StandardError.ReadToEnd(); } catch { }

            if (!File.Exists(temp)) return default;
            string html = File.ReadAllText(temp);
            return ParseBatteryReportHtml(html);
        }
        catch
        {
            return default;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    /// <summary>
    /// Queries all fallback sources in order. <paramref name="allowPowerCfg"/> gates the
    /// slow powercfg report (last resort).
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static BatteryCapacityData Query(bool allowPowerCfg)
    {
        var data = QueryBatteryDevices();

        if (data.FullChargeCapacity <= 0)
            data = data.Merge(QueryFullChargeWmi());

        if (allowPowerCfg && (data.DesignCapacity <= 0 || data.FullChargeCapacity <= 0))
            data = data.Merge(QueryPowerCfgReport());

        return data;
    }
}
