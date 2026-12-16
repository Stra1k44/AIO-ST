using AIO.St.Stress.Models;

namespace AIO.St.Stress;

public interface IStressEngine
{
    StressKind Kind { get; }
    StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct);
}
