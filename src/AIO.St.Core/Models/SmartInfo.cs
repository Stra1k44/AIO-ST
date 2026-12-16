namespace AIO.St.Core.Models;

/// <summary>
/// SMART / reliability information for one physical disk.
/// </summary>
public sealed class SmartInfo
{
    public string Model = "";
    public string MediaType = "";
    public long SizeGb;
    public string Health = "";
    public long PowerOnHours;
    public long Wear;
    public long ReadErrors;
    public long WriteErrors;
    public int TemperatureC;
}
