using System.Diagnostics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

public sealed class CpuStressEngine : IStressEngine
{
    public StressKind Kind => StressKind.Cpu;

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        var samples = new List<StressSample>();
        int errors = 0;
        bool stoppedByTemp = false;
        var sw = Stopwatch.StartNew();
        TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);
        int threads = cfg.ResolveThreads();
        var tracker = cfg.ThreadMode == StressThreadMode.CoreCycling
            ? (cfg.CycleTracker ?? new CoreCycleTracker())
            : null;

        try
        {
            var mod = StressLoadModulator.Ensure(cfg);
            bool extreme = cfg.Mode == StressMode.Extreme;
            using (var load = new CpuLoad(threads, cfg.InstructionSet, mod, extreme,
                       cfg.ThreadMode, cfg.StartCycle, cfg.CycleSeconds, cfg.DataSet, tracker))
            {
                double lastThermal = -10, temp = 0;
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

                    var s = new StressSample
                    {
                        Seconds = sw.Elapsed.TotalSeconds,
                        CpuLoadPct = mod?.CurrentLoadPct ?? 100.0,
                        CoreIndex = tracker?.Current ?? -1
                    };
                    samples.Add(s);
                    ProgressUtil.Report(progress, s);

                    if (ct.WaitHandle.WaitOne(200)) break;
                }
                errors += load.Errors;
            }
        }
        catch
        {
            errors++;
        }

        string coreCycling = tracker != null ? string.Join(" -> ", tracker.Visited()) : "";
        return ResultBuilder.Build(StressKind.Cpu, sw.Elapsed, errors, samples, stoppedByTemp, 0, "",
            mode: cfg.Mode, loadType: cfg.LoadType, threadMode: cfg.ThreadMode,
            effectiveThreads: threads, dataSet: cfg.DataSet, coreCycling: coreCycling);
    }
}
