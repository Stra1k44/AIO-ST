namespace AIO.St.Core.Models;

/// <summary>
/// Aggregated event log summary over the last N days.
/// </summary>
public sealed class EventSummary
{
    public int TotalErrors;
    public int TotalWarnings;
    public List<string> TopProviders = new();   // "WHEA: 2", "Kernel-Power: 1"
    public List<EventItem> Items = new();       // latest 30
}
