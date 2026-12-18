using System.Diagnostics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

public sealed class PowerStressEngine : IStressEngine
{
    public StressKind Kind => StressKind.Power;

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        var samples = new List<StressSample>();
        int errors = 0;
        bool stoppedByTemp = false;
        var sw = Stopwatch.StartNew();
        TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);

        double latestThroughput = 0;
        string unit = "MB/s";
        double diskAvg = 0;
        double diskElapsed = 0;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var diskCfg = new StressConfig
        {
            Kind = StressKind.Disk,
            Duration = duration,
            MaxTemperatureC = 0,
            DiskPath = cfg.DiskPath,
            Threads = cfg.Threads,
            InstructionSet = cfg.InstructionSet,
            MemoryPercent = cfg.MemoryPercent,
            NetworkHost = cfg.NetworkHost,
            Mode = cfg.Mode,
            LoadType = cfg.LoadType
        };

        var sink = new ActionProgress<StressSample>(s =>
        {
            if (s != null) Interlocked.Exchange(ref latestThroughput, s.ThroughputMbps);
        });

        Task<StressResult> diskTask;
        try
        {
            diskTask = Task.Run(() =>
            {
                try { return new DiskStressEngine().Run(diskCfg, sink, cts.Token); }
                catch (Exception ex)
                {
                    return new StressResult { Kind = StressKind.Disk, Errors = 1, Summary = "Disk error: " + ex.Message };
                }
            });
        }
        catch
        {
            diskTask = Task.FromResult(new StressResult { Kind = StressKind.Disk, Errors = 1, Summary = "Disk task failed to start" });
        }

        try
        {
            var mod = StressLoadModulator.Ensure(cfg);
            bool extreme = cfg.Mode == StressMode.Extreme;
            using (var cpu = new CpuLoad(cfg.Threads, cfg.InstructionSet, mod, extreme))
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
                        ThroughputMbps = Volatile.Read(ref latestThroughput)
                    };
                    samples.Add(s);
                    ProgressUtil.Report(progress, s);

                    if (ct.WaitHandle.WaitOne(200)) break;
                }
                errors += cpu.Errors;
            }
        }
        catch
        {
            errors++;
        }
        finally
        {
            try { cts.Cancel(); } catch { }
        }

        try
        {
            if (diskTask.Wait(TimeSpan.FromSeconds(10)) && diskTask.IsCompletedSuccessfully)
            {
                var dr = diskTask.Result;
                if (dr != null)
                {
                    errors += dr.Errors;
                    diskAvg = dr.ThroughputAvg;
                    diskElapsed = dr.Duration.TotalSeconds;
                    if (!string.IsNullOrEmpty(dr.ThroughputUnit)) unit = dr.ThroughputUnit;
                }
            }
            else
            {
                errors++;
            }
        }
        catch
        {
            errors++;
        }

        // Disk share of the combined throughput: disk ran alongside the CPU loop.
        double elapsed = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        double throughputAvg = diskAvg > 0 ? diskAvg * Math.Min(1.0, diskElapsed / elapsed) : 0;

        return ResultBuilder.Build(StressKind.Power, sw.Elapsed, errors, samples, stoppedByTemp, throughputAvg, unit,
            mode: cfg.Mode, loadType: cfg.LoadType);
    }
}
