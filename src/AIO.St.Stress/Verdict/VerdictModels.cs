using AIO.St.Core.Models;
using AIO.St.Stress.Models;

namespace AIO.St.Stress;

public enum VerdictStatus
{
    Ok,
    Warning,
    Critical,
    Unknown
}

public sealed class VerdictItem
{
    public string Area { get; set; } = "";
    public VerdictStatus Status { get; set; } = VerdictStatus.Unknown;
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
}

public interface IVerdictService
{
    List<VerdictItem> Evaluate(
        HardwareInfo hw,
        List<SmartInfo> smart,
        EventSummary events,
        IReadOnlyList<StressResult>? stress,
        IReadOnlyList<BenchmarkResult>? benchmarks,
        IReadOnlyList<SensorItem>? sensors);
}
