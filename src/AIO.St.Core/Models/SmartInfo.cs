namespace AIO.St.Core.Models;

/// <summary>
/// SMART / reliability information for one physical disk.
/// </summary>
public sealed class SmartInfo
{
    public string Model { get; set; } = "";
    public string MediaType { get; set; } = "";
    public long SizeGb { get; set; }
    public string Health { get; set; } = "";
    public long PowerOnHours { get; set; }
    public long Wear { get; set; }
    public long ReadErrors { get; set; }
    public long WriteErrors { get; set; }
    public int TemperatureC { get; set; }
}
