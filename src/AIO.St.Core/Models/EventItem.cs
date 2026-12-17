namespace AIO.St.Core.Models;

/// <summary>
/// Single Windows event log record (Error / Critical / Warning).
/// Level: 1 = Error, 2 = Critical, 3 = Warning.
/// </summary>
public sealed class EventItem
{
    public DateTime Time { get; set; }
    public string Provider { get; set; } = "";
    public int Id { get; set; }
    public int Level { get; set; }
    public string Message { get; set; } = "";
}
