namespace AIO.St.Core.Models;

/// <summary>
/// Complete report payload rendered by IReportService.
/// <para>
/// Stress / Benchmarks hold the result objects produced by the Stress project
/// (<c>AIO.St.Stress.Models.StressResult</c>, <c>AIO.St.Stress.Models.BenchmarkResult</c>).
/// They are typed as <see cref="object"/> here on purpose: Core is the base assembly
/// that Stress references, so Core cannot reference Stress types without a circular
/// dependency. ReportService reads the known members through reflection, so any
/// object with the contract field names (or even a plain string) renders fine.
/// </para>
/// </summary>
public sealed class ReportData
{
    public DateTime Generated = DateTime.Now;
    public HardwareInfo Hardware = new();
    public List<SmartInfo> Smart = new();
    public EventSummary Events = new();
    public List<object> Stress = new();
    public List<object> Benchmarks = new();
    public List<string> Verdict = new();   // "Disk: OK - wear 0%, 29 h", ...
}
