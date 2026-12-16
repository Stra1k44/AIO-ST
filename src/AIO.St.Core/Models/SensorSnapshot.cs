namespace AIO.St.Core.Models;

/// <summary>
/// Point-in-time snapshot of all sensors (one sensor poll).
/// </summary>
public sealed class SensorSnapshot
{
    public DateTime Time = DateTime.Now;
    public List<SensorItem> Sensors = new();
}
