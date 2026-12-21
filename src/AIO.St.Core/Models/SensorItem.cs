namespace AIO.St.Core.Models;

/// <summary>
/// Single sensor reading with session Min/Max.
/// </summary>
public sealed class SensorItem
{
    public string Hardware = "";   // "CPU Package", "GPU Core", "Motherboard"
    /// <summary>Hardware type from LibreHardwareMonitor: "Cpu", "Gpu", "Memory", "Mainboard", "Storage"...</summary>
    public string HardwareType { get; set; } = "";
    public SensorKind Kind { get; set; }
    public string Name { get; set; } = "";
    public double Value { get; set; }
    public string Unit { get; set; } = "";
    public double Min { get; set; }
    public double Max { get; set; }
}
