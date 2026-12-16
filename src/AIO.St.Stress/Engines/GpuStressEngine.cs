using AIO.St.Stress.Models;

namespace AIO.St.Stress.Engines;

/// <summary>
/// GPU stress via OpenGL is not implemented (first iteration simplification):
/// a console/headless process cannot reliably create a WGL context.
/// Returns a graceful result with no exception.
/// </summary>
public sealed class GpuStressEngine : IStressEngine
{
    public const string NotSupportedSummary = "GPU test not supported on this system (OpenGL context unavailable)";

    public StressKind Kind => StressKind.Gpu;

    public static bool IsAvailable => false;

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        try
        {
            return new StressResult
            {
                Kind = StressKind.Gpu,
                Duration = TimeSpan.Zero,
                Errors = 0,
                ThroughputUnit = "",
                Samples = new List<StressSample>(),
                StoppedByTemperature = false,
                Summary = NotSupportedSummary
            };
        }
        catch
        {
            return new StressResult
            {
                Kind = StressKind.Gpu,
                Errors = 0,
                ThroughputUnit = "",
                Samples = new List<StressSample>(),
                Summary = NotSupportedSummary
            };
        }
    }
}
