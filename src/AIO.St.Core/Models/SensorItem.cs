namespace AIO.St.Core.Models;

/// <summary>
/// Single sensor reading with session Min/Max.
/// </summary>
public sealed class SensorItem
{
    public string Hardware = "";   // "CPU Package", "GPU Core", "Motherboard"
    public SensorKind Kind;
    public string Name = "";
    public double Value;
    public string Unit = "";
    public double Min;
    public double Max;
}
