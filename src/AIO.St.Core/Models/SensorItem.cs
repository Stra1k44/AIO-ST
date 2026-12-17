namespace AIO.St.Core.Models;

/// <summary>
/// Single sensor reading with session Min/Max.
/// </summary>
public sealed class SensorItem
{
    public string Hardware = "";   // "CPU Package", "GPU Core", "Motherboard"
    public SensorKind Kind { get; set; }
    public string Name { get; set; } = "";
    public double Value { get; set; }
    public string Unit { get; set; } = "";
    public double Min { get; set; }
    public double Max { get; set; }
}
