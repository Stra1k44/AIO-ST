using System.Diagnostics;
using AIO.St.Stress.Engines;
using AIO.St.Stress.Models;

namespace AIO.St.Stress.Benchmarks;

/// <summary>
/// GPGPU benchmark: runs the synthetic OpenGL 4.3 compute stress engine for a fixed
/// duration and reports the compute dispatch throughput (iter/s). If compute is not
/// available (fallback to the OpenGL render shader or no context), Score is 0 and
/// Details explains why without throwing.
/// </summary>
public sealed class GpgpuBenchmark
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(4);

    public BenchmarkResult Run(TimeSpan? duration = null)
    {
        const string name = "GPGPU";
        var work = duration.HasValue && duration.Value > TimeSpan.Zero ? duration.Value : DefaultDuration;
        try
        {
            var engine = new GpuComputeStressEngine();
            var config = new StressConfig
            {
                Kind = StressKind.GpuCompute,
                Duration = work,
                MaxTemperatureC = 0 // fixed duration: never stop on temperature
            };

            var sw = Stopwatch.StartNew();
            var result = engine.Run(config, null!, CancellationToken.None);
            sw.Stop();

            if (result == null)
            {
                return new BenchmarkResult
                {
                    Name = name,
                    Score = 0,
                    Unit = "iter/s",
                    Details = "compute unavailable: no result from GPU compute engine"
                };
            }

            string summary = result.Summary ?? "";
            bool fallback = summary.Contains(GpuComputeStressEngine.FallbackNote, StringComparison.Ordinal)
                || summary.Contains(GpuComputeStressEngine.NotSupportedSummary, StringComparison.OrdinalIgnoreCase)
                || summary.Contains("not supported", StringComparison.OrdinalIgnoreCase);

            if (fallback)
            {
                return new BenchmarkResult
                {
                    Name = name,
                    Score = 0,
                    Unit = "iter/s",
                    Details = "compute unavailable: " + (string.IsNullOrWhiteSpace(summary)
                        ? "OpenGL 4.3 compute not supported"
                        : summary)
                };
            }

            double iterPerSec = result.ThroughputAvg;
            if (double.IsNaN(iterPerSec) || double.IsInfinity(iterPerSec) || iterPerSec < 0) iterPerSec = 0;

            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(iterPerSec, 1),
                Unit = "iter/s",
                Details = $"{result.Duration.TotalSeconds:0.0} s compute, {result.Samples.Count} samples, {result.Errors} errors"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult
            {
                Name = name,
                Score = 0,
                Unit = "iter/s",
                Details = "compute unavailable: " + ex.Message
            };
        }
    }
}
