namespace AIO.St.Core.Models;

/// <summary>
/// Static hardware / OS summary collected through WMI.
/// </summary>
public sealed class HardwareInfo
{
    public string BoardManufacturer = "";
    public string BoardProduct = "";
    public string BiosVersion = "";
    public string BiosDate = "";
    public string CpuName = "";
    public int CpuCores;
    public int CpuThreads;
    public double RamTotalGb;
    public string RamModules = "";   // "BANK0: 4 GB Patriot 2133; ..."
    public string RamSummary { get; set; } = "";   // "Модулей: 2, суммарно 16 ГБ, режим DDR4-3200"
    public List<RamModuleInfo> RamModuleList { get; set; } = new();   // per-module SMBIOS Type 17 data
    public BatteryInfo BatteryInfo { get; set; } = new();   // battery / UPS; Present=false on desktop
    public string Disks = "";        // "Samsung 870 QVO 2TB (SATA, 1863 GB)"
    public string Gpus = "";         // "Intel HD Graphics 630 (driver 26.20.100.7528)"
    public string OsCaption = "";
    public string OsBuild = "";
    public string HostName = "";
    public string Devices = "";        // "Class | Name | Status; ..." (PnP, significant classes)
    public string ProblemDevices = ""; // "Class | Name | ErrorCode; ..." (ConfigManagerErrorCode != 0)
    public string Drivers = "";        // "DeviceName | DriverVersion | DriverProvider | DriverDate; ..." (Win32_PnPSignedDriver)
}
