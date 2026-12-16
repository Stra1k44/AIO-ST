namespace AIO.St.Core.Models;

/// <summary>
/// Single Windows event log record (Error / Critical / Warning).
/// Level: 1 = Error, 2 = Critical, 3 = Warning.
/// </summary>
public sealed class EventItem
{
    public DateTime Time;
    public string Provider = "";
    public int Id;
    public int Level;
    public string Message = "";
}
