namespace AIO.St.Core.Models;

/// <summary>
/// Aggregated event log summary over the last N days.
/// </summary>
public sealed class EventSummary
{
    public int TotalErrors;
    public int TotalWarnings;
    public int WheaErrors;                      // hardware errors (WHEA provider, Error level)
    public List<string> TopProviders = new();   // "WHEA: 2", "Kernel-Power: 1"
    public List<EventGroup> Groups = new();     // top-8 providers with explanations
    public List<EventItem> Items = new();       // latest 30
}

/// <summary>
/// Grouped event log records by provider with a human-readable explanation.
/// </summary>
public sealed class EventGroup
{
    public string Provider { get; set; } = "";
    public int Count { get; set; }
    public int Errors { get; set; }
    public int Warnings { get; set; }
    public string Explanation { get; set; } = "";
    public string Sample { get; set; } = "";
}
