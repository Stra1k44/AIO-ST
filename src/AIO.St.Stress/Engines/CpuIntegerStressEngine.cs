using System.Diagnostics;
using System.Runtime.Intrinsics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

/// <summary>
/// Целочисленная SIMD-нагрузка (Vector256&lt;int&gt; / Vector256&lt;long&gt;: multiply/add/xor).
/// N потоков, каждый чанк сверяется с эталоном -> расхождение = ошибка.
/// </summary>
public sealed class CpuIntegerStressEngine : IStressEngine, IStressErrorCounter
{
    private const int ChunkIterations = 100_000;

    // Windows 11 Power Throttling: не даём фоновому процессу уйти на E-ядра.
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr hProcess, int infoClass, ref PowerThrottlingState info, int size);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }

    static CpuIntegerStressEngine()
    {
        try
        {
            var state = new PowerThrottlingState { Version = 1, ControlMask = 1, StateMask = 0 };
            SetProcessInformation(Process.GetCurrentProcess().Handle, 4, ref state,
                System.Runtime.InteropServices.Marshal.SizeOf<PowerThrottlingState>());
        }
        catch { }
    }

    public StressKind Kind => StressKind.Integer;

    private volatile IntegerLoad? _load;

    public int ErrorCount => _load?.Errors ?? 0;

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
            using (var load = new IntegerLoad(threads, ct, mod, extreme,
                       cfg.ThreadMode, cfg.StartCycle, cfg.CycleSeconds, cfg.DataSet, tracker))
            {
                _load = load;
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
        finally
        {
            _load = null;
        }

        string coreCycling = tracker != null ? string.Join(" -> ", tracker.Visited()) : "";
        return ResultBuilder.Build(StressKind.Integer, sw.Elapsed, errors, samples, stoppedByTemp, 0, "",
            mode: cfg.Mode, loadType: cfg.LoadType, threadMode: cfg.ThreadMode,
            effectiveThreads: threads, dataSet: cfg.DataSet, coreCycling: coreCycling);
    }

    private sealed class IntegerLoad : IDisposable
    {
        private readonly Thread[] _threads;
        private readonly CancellationToken _ct;
        private readonly StressLoadModulator? _modulator;
        private readonly int _chunkIterations;
        private readonly int _startCycle;
        private readonly int _cycleSeconds;
        private readonly int _workingSetBytes;
        private readonly CoreCycleTracker? _tracker;
        private volatile bool _stop;
        private int _errors;

        public int Errors => Volatile.Read(ref _errors);

        public IntegerLoad(int threads, CancellationToken ct, StressLoadModulator? modulator = null, bool extreme = false,
            StressThreadMode threadMode = StressThreadMode.Auto, int startCycle = 0, int cycleSeconds = 60,
            StressDataSet dataSet = StressDataSet.Large, CoreCycleTracker? tracker = null)
        {
            _ct = ct;
            _modulator = modulator;
            _chunkIterations = extreme ? ChunkIterations * 2 : ChunkIterations; // Extreme: чанк ×2 между сверками
            _startCycle = startCycle;
            _cycleSeconds = Math.Max(1, cycleSeconds);
            _workingSetBytes = StressDataSetInfo.WorkingSetBytes(dataSet);
            _tracker = tracker;
            int count = threadMode == StressThreadMode.CoreCycling
                ? 1
                : threads <= 0 ? Environment.ProcessorCount : threads;
            count = Math.Clamp(count, 1, 256);
            _threads = new Thread[count];
            for (int i = 0; i < count; i++)
            {
                int index = i;
                var t = threadMode == StressThreadMode.CoreCycling
                    ? new Thread(() => CyclingWorker())
                    : new Thread(() => Worker(index));
                t.IsBackground = true;
                t.Name = $"AIO-ST CPU integer stress {index}";
                if (extreme)
                {
                    try { t.Priority = ThreadPriority.Highest; } catch { }
                }
                _threads[i] = t;
            }
            if (threadMode == StressThreadMode.CoreCycling)
            {
                int start = CoreCycler.NormalizeStart(startCycle);
                _tracker?.Report(start);
            }
            for (int i = 0; i < _threads.Length; i++)
            {
                try { _threads[i].Start(); }
                catch { Interlocked.Increment(ref _errors); }
            }
        }

        private void Worker(int index)
        {
            try
            {
                int seed = 101 + index * 7;
                long expected = ComputeChunk(seed, _chunkIterations);
                byte[]? ws = _workingSetBytes > 0 ? new byte[_workingSetBytes] : null;
                double wsExpected = ws != null ? StressDataSetInfo.Touch(ws, seed) : 0;
                while (!_stop && !_ct.IsCancellationRequested)
                {
                    _modulator?.Throttle(_ct);
                    if (_stop || _ct.IsCancellationRequested) break;
                    long sum = ComputeChunk(seed, _chunkIterations);
                    if (sum != expected) Interlocked.Increment(ref _errors);
                    if (ws != null && StressDataSetInfo.Touch(ws, seed) != wsExpected)
                        Interlocked.Increment(ref _errors);
                }
            }
            catch
            {
                Interlocked.Increment(ref _errors);
            }
        }

        /// <summary>Core Cycling: один поток на одном ядре, смена ядра каждые CycleSeconds.</summary>
        private void CyclingWorker()
        {
            try
            {
                long cycleTicks = (long)_cycleSeconds * Stopwatch.Frequency;
                long nextSwitch = cycleTicks;
                long cyclesDone = 0;
                int core = CoreCycler.NormalizeStart(_startCycle);
                var sw = Stopwatch.StartNew();
                byte[]? ws = _workingSetBytes > 0 ? new byte[_workingSetBytes] : null;

                CoreCycler.PinToCore(core);
                _tracker?.Report(core);
                int seed = 101 + core * 7;
                long expected = ComputeChunk(seed, _chunkIterations);
                double wsExpected = ws != null ? StressDataSetInfo.Touch(ws, seed) : 0;

                while (!_stop && !_ct.IsCancellationRequested)
                {
                    long elapsed = sw.ElapsedTicks;
                    if (elapsed >= nextSwitch)
                    {
                        long due = elapsed / cycleTicks;
                        if (due <= cyclesDone) due = cyclesDone + 1;
                        cyclesDone = due;
                        nextSwitch = (due + 1) * cycleTicks;
                        core = CoreCycler.CoreAfter(_startCycle, (int)(due % int.MaxValue));
                        CoreCycler.PinToCore(core);
                        _tracker?.Report(core);
                        seed = 101 + core * 7;
                        expected = ComputeChunk(seed, _chunkIterations);
                        if (ws != null) wsExpected = StressDataSetInfo.Touch(ws, seed);
                    }

                    _modulator?.Throttle(_ct);
                    if (_stop || _ct.IsCancellationRequested) break;
                    long sum = ComputeChunk(seed, _chunkIterations);
                    if (sum != expected) Interlocked.Increment(ref _errors);
                    if (ws != null && StressDataSetInfo.Touch(ws, seed) != wsExpected)
                        Interlocked.Increment(ref _errors);
                }
            }
            catch
            {
                Interlocked.Increment(ref _errors);
            }
        }

        private static long ComputeChunk(int seed, int iterations)
        {
            unchecked
            {
                // Phase 1: 8 x int32 (AVX2)
                Vector256<int> a = Vector256.Create(
                    seed, seed + 1, seed + 2, seed + 3, seed + 4, seed + 5, seed + 6, seed + 7);
                Vector256<int> mul = Vector256.Create(
                    1664525, 1013904223, 22695477, 1103515245, 134775813, 69069, 214013, 2531011);
                Vector256<int> add = Vector256.Create(
                    seed * 31 + 7, seed * 17 + 3, seed * 13 + 1, seed * 11 + 5,
                    seed * 7 + 9, seed * 5 + 11, seed * 3 + 13, seed + 15);
                for (int i = 0; i < iterations; i++)
                {
                    a = Vector256.Add(Vector256.Multiply(a, mul), add);
                    a = Vector256.Xor(a, Vector256.ShiftRightLogical(a, 13));
                }
                long sum = 0;
                for (int e = 0; e < Vector256<int>.Count; e++) sum += a.GetElement(e);

                // Phase 2: 4 x int64
                Vector256<long> lo = Vector256.Create((long)seed, seed + 1L, seed + 2L, seed + 3L);
                Vector256<long> lmul = Vector256.Create(
                    6364136223846793005L, 2862933555777941757L, 3202034522624059733L, 3935559000370003845L);
                Vector256<long> ladd = Vector256.Create(
                    unchecked((long)seed * unchecked((long)0x9E3779B97F4A7C15UL) + 1),
                    unchecked((long)seed * unchecked((long)0xBF58476D1CE4E5B9UL) + 2),
                    unchecked((long)seed * unchecked((long)0x94D049BB133111EBUL) + 3),
                    unchecked((long)seed * unchecked((long)0xD6E8FEB86659FD93UL) + 4));
                int longIterations = iterations / 2 + 1;
                for (int i = 0; i < longIterations; i++)
                {
                    lo = Vector256.Add(Vector256.Multiply(lo, lmul), ladd);
                    lo = Vector256.Xor(lo, Vector256.ShiftRightLogical(lo, 29));
                }
                for (int e = 0; e < Vector256<long>.Count; e++) sum += lo.GetElement(e);
                return sum;
            }
        }

        public void Stop()
        {
            _stop = true;
            foreach (var t in _threads)
            {
                try
                {
                    if (t != null && t.IsAlive) t.Join(2000);
                }
                catch { }
            }
        }

        public void Dispose() => Stop();
    }
}
