namespace AIO.St.Core.Models;

/// <summary>
/// One RAM module as reported by Win32_PhysicalMemory (SMBIOS Type 17 data).
/// Timings (CL/tRCD/tRP) are not exposed by WMI and require SMBus access.
/// </summary>
public sealed class RamModuleInfo
{
    public string DeviceLocator { get; set; } = "";
    public string BankLabel { get; set; } = "";
    public double CapacityGb { get; set; }

    /// <summary>Win32_PhysicalMemory.Speed — rated / declared speed, MHz.</summary>
    public int Speed { get; set; }

    /// <summary>Win32_PhysicalMemory.ConfiguredClockSpeed — actual running clock, MHz.</summary>
    public int ConfiguredClockSpeed { get; set; }

    public string Manufacturer { get; set; } = "";
    public string PartNumber { get; set; } = "";
    public string SerialNumber { get; set; } = "";

    /// <summary>Raw Win32_PhysicalMemory.SMBIOSMemoryType code (20=DDR, 24=DDR3, 26=DDR4, 34=DDR5).</summary>
    public int SmbiosMemoryType { get; set; }

    /// <summary>Decoded memory type: DDR / DDR2 / DDR3 / DDR4 / DDR5, empty when unknown.</summary>
    public string MemoryType { get; set; } = "";

    /// <summary>Timings string; empty because timings are unavailable without SMBus.</summary>
    public string Timings { get; set; } = "";
}
