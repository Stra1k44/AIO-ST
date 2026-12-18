using System.Diagnostics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

public sealed class MemoryStressEngine : IStressEngine
{
    public StressKind Kind => StressKind.Memory;

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        var samples = new List<StressSample>();
        int errors = 0;
        bool stoppedByTemp = false;
        var sw = Stopwatch.StartNew();
        TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);
        var blocks = new List<byte[]>();
        long bytesTouched = 0;

        try
        {
            blocks = MemoryBurner.Allocate(cfg.MemoryPercent, out int allocErrors, cfg.DataSet);
            errors += allocErrors;
            if (blocks.Count == 0)
            {
                return ResultBuilder.Build(StressKind.Memory, sw.Elapsed, errors + 1, samples, false, 0, "MB/s",
                    "RAM: memory allocation failed", threadMode: cfg.ThreadMode,
                    effectiveThreads: cfg.ResolveThreads(), dataSet: cfg.DataSet);
            }

            var mod = StressLoadModulator.Ensure(cfg);
            bool extreme = cfg.Mode == StressMode.Extreme;
            int memOps = extreme ? 2048 : 1024; // Extreme: больший батч случайных операций за раз

            uint rng = 0x9E3779B9u;
            double lastThermal = -10, temp = 0, lastSample = 0;
            long lastBytes = 0;
            long windowTicks = Stopwatch.Frequency / 5; // 200 ms

            while (sw.Elapsed < duration && !ct.IsCancellationRequested)
            {
                if (sw.Elapsed.TotalSeconds - lastThermal >= 2.0)
                {
                    lastThermal = sw.Elapsed.TotalSeconds;
                    temp = ThermalMonitor.ReadTempC();
                }
                if (cfg.MaxTemperatureC > 0 && temp > cfg.MaxTemperatureC)
                {
                    stoppedByTemp = true;
                    break;
                }

                long start = Stopwatch.GetTimestamp();
                while (Stopwatch.GetTimestamp() - start < windowTicks)
                {
                    if (ct.IsCancellationRequested) break;
                    if (mod != null)
                    {
                        mod.Throttle(ct);
                        if (ct.IsCancellationRequested) break;
                    }
                    bytesTouched += MemoryBurner.RandomOps(blocks, ref rng, memOps, ref errors);
                }

                double now = sw.Elapsed.TotalSeconds;
                double dt = Math.Max(0.001, now - lastSample);
                lastSample = now;
                long delta = bytesTouched - lastBytes;
                lastBytes = bytesTouched;

                var s = new StressSample
                {
                    Seconds = now,
                    CpuLoadPct = mod?.CurrentLoadPct ?? 0.0,
                    ThroughputMbps = delta / 1_048_576.0 / dt,
                    RamUsedPct = MemoryStatus.UsedPct()
                };
                samples.Add(s);
                ProgressUtil.Report(progress, s);
            }
        }
        catch
        {
            errors++;
        }
        finally
        {
            MemoryBurner.Release(blocks);
        }

        double avg = sw.Elapsed.TotalSeconds > 0.001
            ? bytesTouched / 1_048_576.0 / sw.Elapsed.TotalSeconds
            : 0;
        return ResultBuilder.Build(StressKind.Memory, sw.Elapsed, errors, samples, stoppedByTemp, avg, "MB/s",
            mode: cfg.Mode, loadType: cfg.LoadType, threadMode: cfg.ThreadMode,
            effectiveThreads: cfg.ResolveThreads(), dataSet: cfg.DataSet);
    }
}
