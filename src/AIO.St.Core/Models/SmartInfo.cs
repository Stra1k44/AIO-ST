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

    /// <summary>
    /// True when no usable reliability counters were reported: wear 0, temperature 0
    /// and hours not reported (0 or the -1 sentinel). Single source of truth for the
    /// dashboard row and the verdict so both agree.
    /// </summary>
    public bool CountersUnavailable =>
        Wear <= 0 && PowerOnHours <= 0 && TemperatureC <= 0;
}
