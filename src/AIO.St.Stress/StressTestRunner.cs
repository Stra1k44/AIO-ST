using System.Diagnostics;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress.Engines;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress;

public sealed class StressTestRunner
{
    private const int SampleIntervalMs = 200;

    private readonly ISensorService? _sensors;

    public StressTestRunner(ISensorService sensors)
    {
        _sensors = sensors;
    }

    public static IReadOnlyList<StressKind> SupportedKinds { get; } = new[]
    {
        StressKind.Cpu, StressKind.CpuRam, StressKind.Memory, StressKind.Gpu,
        StressKind.Disk, StressKind.Power, StressKind.Network, StressKind.Vram,
        StressKind.Integer, StressKind.Cache, StressKind.Linpack,
        StressKind.GpuVariable, StressKind.GpuAdaptive, StressKind.DiskRead, StressKind.DiskWrite,
        StressKind.GpuCompute, StressKind.DiskRandom, StressKind.DiskMix, StressKind.GpuD3D11
    };

    public async Task<StressResult> RunAsync(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        IStressEngine engine;
        try { engine = CreateEngine(cfg.Kind); }
        catch (Exception ex) { return ErrorResult(cfg.Kind, "Engine init error: " + ex.Message); }

        // Variable load: единый модулятор на прогон (движки берут его из конфига).
        StressLoadModulator? modulator = null;
        if (cfg.LoadType == StressLoadType.Variable)
        {
            modulator = new StressLoadModulator();
            cfg.LoadModulator = modulator;
        }
        else
        {
            cfg.LoadModulator = null;
        }

        // Core Cycling: общий трекер текущего ядра для движка и сэмплов раннера/CLI.
        cfg.CycleTracker = cfg.ThreadMode == StressThreadMode.CoreCycling ? new CoreCycleTracker() : null;

        var samples = new List<StressSample>();
        var sw = Stopwatch.StartNew();
        double latestThroughput = 0;
        var sink = new ActionProgress<StressSample>(s =>
        {
            if (s != null) Volatile.Write(ref latestThroughput, s.ThroughputMbps);
        });

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bool stoppedByTemp = false;
        bool stoppedByError = false;

        Task<StressResult> engineTask;
        try
        {
            engineTask = Task.Run(() =>
            {
                try
                {
                    return engine.Run(cfg, sink, linked.Token) ?? ErrorResult(cfg.Kind, "Engine returned null");
                }
                catch (Exception ex)
                {
                    return ErrorResult(cfg.Kind, "Engine error: " + ex.Message);
                }
            });
        }
        catch (Exception ex)
        {
            return ErrorResult(cfg.Kind, "Engine start error: " + ex.Message);
        }

        try
        {
            while (!engineTask.IsCompleted && !linked.IsCancellationRequested)
            {
                try
                {
                    var v = ReadSensors(_sensors);
                    bool cpuBoundKind = cfg.Kind is StressKind.Cpu or StressKind.CpuRam or StressKind.Power
                            or StressKind.Integer or StressKind.Cache or StressKind.Linpack;
                    if (v.CpuLoad <= 0 && (cpuBoundKind || (modulator != null && cfg.Kind == StressKind.Memory)))
                        // CPU-bound engine: датчиков нет -> движок сам задаёт загрузку (100% в Steady,
                        // цикл 100%→15% в Variable — тогда показываем целевую нагрузку модулятора).
                        v.CpuLoad = modulator != null ? modulator.CurrentLoadPct : 100.0;
                    double thr = Volatile.Read(ref latestThroughput);
                    var sample = new StressSample
                    {
                        Seconds = sw.Elapsed.TotalSeconds,
                        CpuLoadPct = v.CpuLoad,
                        CpuTempC = v.CpuTemp,
                        CpuClockMhz = v.CpuClock,
                        CpuPowerW = v.CpuPower,
                        GpuLoadPct = v.GpuLoad,
                        GpuTempC = v.GpuTemp,
                        RamUsedPct = v.RamPct,
                        ThroughputMbps = thr,
                        CoreIndex = cfg.CycleTracker?.Current ?? -1
                    };
                    samples.Add(sample);
                    try { progress?.Report(sample); } catch { }

                    if (cfg.StopOnFirstError && engine is IStressErrorCounter ec && ec.ErrorCount > 0)
                    {
                        stoppedByError = true;
                        try { linked.Cancel(); } catch { }
                        break;
                    }

                    double tempLimit = cfg.Kind is StressKind.Gpu or StressKind.Vram
                            or StressKind.GpuVariable or StressKind.GpuAdaptive or StressKind.GpuCompute
                            or StressKind.GpuD3D11 or StressKind.Power
                        ? (cfg.MaxGpuTemperatureC > 0 ? cfg.MaxGpuTemperatureC : cfg.MaxTemperatureC)
                        : cfg.MaxTemperatureC;
                    if (tempLimit > 0)
                    {
                        double monitored = cfg.Kind is StressKind.Gpu or StressKind.Vram
                                or StressKind.GpuVariable or StressKind.GpuAdaptive or StressKind.GpuCompute
                                or StressKind.GpuD3D11
                            ? Math.Max(v.GpuTemp, v.CpuTemp)
                            : Math.Max(v.CpuTemp, cfg.Kind == StressKind.Power ? v.GpuTemp : 0);
                        if (monitored > tempLimit)
                        {
                            stoppedByTemp = true;
                            try { linked.Cancel(); } catch { }
                            break;
                        }
                    }
                }
                catch { }

                if (ct.IsCancellationRequested)
                {
                    try { linked.Cancel(); } catch { }
                    break;
                }

                try { await Task.Delay(SampleIntervalMs, linked.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
        catch { }

        if (ct.IsCancellationRequested)
        {
            try { linked.Cancel(); } catch { }
        }

        StressResult engineResult;
        try
        {
            engineResult = await engineTask.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            engineResult = ErrorResult(cfg.Kind, "Engine did not stop in time");
        }
        catch (Exception ex)
        {
            engineResult = ErrorResult(cfg.Kind, "Engine error: " + ex.Message);
        }
        if (engineResult == null) engineResult = ErrorResult(cfg.Kind, "Engine returned null");

        // Unsupported / empty-engine passthrough (e.g. GPU: "GPU test not supported ...").
        if (cfg.Kind is StressKind.Gpu or StressKind.Vram or StressKind.GpuVariable or StressKind.GpuAdaptive
                or StressKind.GpuCompute or StressKind.GpuD3D11
            && engineResult.Samples.Count == 0 && engineResult.Errors == 0
            && !string.IsNullOrEmpty(engineResult.Summary))
        {
            return engineResult;
        }

        if (samples.Count == 0 && engineResult.Samples.Count > 0)
            samples.AddRange(engineResult.Samples);

        double throughputAvg = engineResult.ThroughputAvg;
        if (throughputAvg <= 0)
        {
            double sum = 0; int n = 0;
            foreach (var s in samples)
            {
                if (s != null && s.ThroughputMbps > 0) { sum += s.ThroughputMbps; n++; }
            }
            throughputAvg = n > 0 ? sum / n : 0;
        }

        int errors = engineResult.Errors;
        bool stopped = stoppedByTemp || engineResult.StoppedByTemperature;
        if (cfg.StopOnFirstError && errors > 0) stoppedByError = true;

        TimeSpan duration = sw.Elapsed;
        if (duration <= TimeSpan.Zero) duration = engineResult.Duration;

        string? summaryOverride = null;
        if (cfg.Kind == StressKind.Network && !string.IsNullOrEmpty(engineResult.Summary) && !stopped)
            summaryOverride = engineResult.Summary;
        else if (cfg.Kind == StressKind.GpuCompute && !string.IsNullOrEmpty(engineResult.Summary)
                 && engineResult.Summary.Contains(GpuComputeStressEngine.FallbackNote, StringComparison.Ordinal))
            summaryOverride = engineResult.Summary;
        else if (cfg.Kind == StressKind.GpuD3D11 && !string.IsNullOrEmpty(engineResult.Summary)
                 && engineResult.Summary.Contains(GpuD3D11ComputeStressEngine.FallbackNote, StringComparison.Ordinal))
            summaryOverride = engineResult.Summary;
        else if (samples.Count == 0 && !string.IsNullOrWhiteSpace(engineResult.Summary) && errors > 0)
            summaryOverride = engineResult.Summary;

        // Для Summary-ов, собранных движком (Network/GPU-fallback/ошибки), добавляем пометку
        // Extreme/Variable, если её там ещё нет (обычный BuildSummary добавляет её сам).
        if (summaryOverride != null)
        {
            if (cfg.Mode == StressMode.Extreme
                && !summaryOverride.Contains("extreme mode", StringComparison.OrdinalIgnoreCase))
                summaryOverride += "; " + ResultBuilder.ModeNote(cfg.Kind, StressMode.Extreme, StressLoadType.Steady);
            if (cfg.LoadType == StressLoadType.Variable
                && !summaryOverride.Contains("variable load", StringComparison.OrdinalIgnoreCase))
                summaryOverride += "; " + ResultBuilder.ModeNote(cfg.Kind, StressMode.Normal, StressLoadType.Variable);
        }

        try
        {
            string coreCycling = cfg.CycleTracker != null ? string.Join(" -> ", cfg.CycleTracker.Visited()) : "";
            return ResultBuilder.Build(cfg.Kind, duration, errors, samples, stopped, throughputAvg,
                engineResult.ThroughputUnit ?? "", summaryOverride, stoppedByError,
                mode: cfg.Mode, loadType: cfg.LoadType, threadMode: cfg.ThreadMode,
                effectiveThreads: cfg.ResolveThreads(), dataSet: cfg.DataSet, coreCycling: coreCycling);
        }
        catch (Exception ex)
        {
            return ErrorResult(cfg.Kind, "Aggregation error: " + ex.Message);
        }
    }

    private static IStressEngine CreateEngine(StressKind kind) => kind switch
    {
        StressKind.Cpu => new CpuStressEngine(),
        StressKind.CpuRam => new CpuRamStressEngine(),
        StressKind.Memory => new MemoryStressEngine(),
        StressKind.Gpu => new GpuStressEngine(GpuStressMode.Fixed),
        StressKind.GpuCompute => new GpuComputeStressEngine(),
        StressKind.GpuD3D11 => new GpuD3D11ComputeStressEngine(),
        StressKind.GpuVariable => new GpuStressEngine(GpuStressMode.Variable),
        StressKind.GpuAdaptive => new GpuStressEngine(GpuStressMode.Adaptive),
        StressKind.Disk => new DiskStressEngine(DiskStressMode.Combined),
        StressKind.DiskRead => new DiskStressEngine(DiskStressMode.Read),
        StressKind.DiskWrite => new DiskStressEngine(DiskStressMode.Write),
        StressKind.DiskRandom => new DiskRandomStressEngine(DiskRandomMode.ReadWriteVerify),
        StressKind.DiskMix => new DiskRandomStressEngine(DiskRandomMode.Mix),
        StressKind.Power => new PowerStressEngine(),
        StressKind.Network => new NetworkStressEngine(),
        StressKind.Vram => new VramStressEngine(),
        StressKind.Integer => new CpuIntegerStressEngine(),
        StressKind.Cache => new CpuCacheStressEngine(),
        StressKind.Linpack => new CpuLinpackStressEngine(),
        _ => new CpuStressEngine()
    };

    private static StressResult ErrorResult(StressKind kind, string message) => new()
    {
        Kind = kind,
        Duration = TimeSpan.Zero,
        Errors = 1,
        ThroughputUnit = "",
        Samples = new List<StressSample>(),
        Summary = message
    };

    private sealed class SensorValues
    {
        public double CpuLoad, CpuTemp, CpuClock, CpuPower;
        public double GpuLoad, GpuTemp, RamPct;
    }

    private static SensorValues ReadSensors(ISensorService? sensors)
    {
        var v = new SensorValues();

        if (sensors == null)
        {
            v.RamPct = MemoryStatus.UsedPct();
            return v;
        }

        IReadOnlyList<SensorItem> items;
        try { sensors.Update(); } catch { }
        try { items = sensors.GetAll(); }
        catch { items = Array.Empty<SensorItem>(); }

        double cpuLoad = 0, cpuLoadFallback = 0, cpuTemp = 0, cpuTempFallback = 0;
        double cpuClock = 0, cpuClockFallback = 0, cpuPower = 0, cpuPowerFallback = 0;
        double gpuLoad = 0, gpuTemp = 0, ramLoad = 0;

        if (items != null)
        {
            foreach (var s in items)
            {
                if (s == null) continue;
                string hw = s.Hardware ?? "";
                string name = s.Name ?? "";

                bool isGpu = hw.Contains("GPU", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("GeForce", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("Graphics", StringComparison.OrdinalIgnoreCase);
                bool isCpu = hw.Contains("CPU", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("Processor", StringComparison.OrdinalIgnoreCase)
                             || (hw.Contains("Core", StringComparison.OrdinalIgnoreCase) && !isGpu
                                 && !hw.Contains("Graphics", StringComparison.OrdinalIgnoreCase));
                bool isMem = hw.Contains("Memory", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("RAM", StringComparison.OrdinalIgnoreCase);
                double val = s.Value;
                if (double.IsNaN(val) || double.IsInfinity(val)) continue;

                switch (s.Kind)
                {
                    case SensorKind.Temperature:
                        if (isCpu && !isGpu)
                        {
                            // LHM отдаёт «CPU Core #N Distance to TjMax» как Temperature, но это
                            // запас до TjMax в градусах (больше = холоднее). В покое он 55–61 °C,
                            // под нагрузкой падает до 25–35 °C — как «температура CPU» он даёт
                            // ровно противоположную картину (в покое «жарко», под нагрузкой «не растёт»).
                            if (!IsInvertedTemperature(name))
                            {
                                if (IsPrimaryCpuTemperature(name))
                                {
                                    if (val > cpuTemp) cpuTemp = val;
                                }
                                else if (val > cpuTempFallback) cpuTempFallback = val;
                            }
                        }
                        if (isGpu && val > gpuTemp) gpuTemp = val;
                        break;
                    case SensorKind.Load:
                        if (isCpu && !isGpu)
                        {
                            if (name.Contains("Total", StringComparison.OrdinalIgnoreCase)
                                || name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                            {
                                if (val > cpuLoad) cpuLoad = val;
                            }
                            else if (val > cpuLoadFallback) cpuLoadFallback = val;
                        }
                        if (isGpu && val > gpuLoad) gpuLoad = val;
                        if (isMem && !isCpu && !isGpu && val > ramLoad) ramLoad = val;
                        break;
                    case SensorKind.Clock:
                        if (isCpu && !isGpu)
                        {
                            if (name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                            {
                                if (val > cpuClock) cpuClock = val;
                            }
                            else if (val > cpuClockFallback) cpuClockFallback = val;
                        }
                        break;
                    case SensorKind.Power:
                        if (isCpu && !isGpu)
                        {
                            if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                            {
                                if (val > cpuPower) cpuPower = val;
                            }
                            else if (val > cpuPowerFallback) cpuPowerFallback = val;
                        }
                        break;
                }
            }
        }

        v.CpuLoad = cpuLoad > 0 ? cpuLoad : cpuLoadFallback;
        v.CpuTemp = cpuTemp > 0 ? cpuTemp : cpuTempFallback;
        v.CpuClock = cpuClock > 0 ? cpuClock : cpuClockFallback;
        v.CpuPower = cpuPower > 0 ? cpuPower : cpuPowerFallback;
        v.GpuLoad = gpuLoad;
        v.GpuTemp = gpuTemp;
        v.RamPct = ramLoad > 0 ? ramLoad : MemoryStatus.UsedPct();
        return v;
    }

    /// <summary>Инвертированная метрика LHM: «Distance to TjMax» — это не температура, а запас до TjMax.</summary>
    private static bool IsInvertedTemperature(string? name)
    {
        string n = name ?? string.Empty;
        return n.Contains("Distance", StringComparison.OrdinalIgnoreCase)
               || n.Contains("TjMax", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Основные датчики температуры CPU (пакет/максимум ядра/Tctl-Tdie), а не отдельные ядра.</summary>
    private static bool IsPrimaryCpuTemperature(string? name)
    {
        string n = name ?? string.Empty;
        return n.Contains("Package", StringComparison.OrdinalIgnoreCase)
               || n.Contains("Core Max", StringComparison.OrdinalIgnoreCase)
               || n.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
               || n.Contains("Tdie", StringComparison.OrdinalIgnoreCase);
    }
}
