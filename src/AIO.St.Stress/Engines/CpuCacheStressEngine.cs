using System.Diagnostics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

/// <summary>
/// Нагрузка на кэши CPU: каждый поток гоняет случайные чтения/записи по буферам
/// L1 (32 КБ) и L2 (256 КБ). Контрольная сумма каждого чанка сверяется с эталоном ->
/// расхождение = ошибка.
/// </summary>
public sealed class CpuCacheStressEngine : IStressEngine, IStressErrorCounter
{
    private const int L1Size = 32 * 1024;
    private const int L2Size = 256 * 1024;
    private const int ChunkAccesses = 200_000;

    public StressKind Kind => StressKind.Cache;

    private volatile CacheLoad? _load;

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

        try
        {
            var mod = StressLoadModulator.Ensure(cfg);
            bool extreme = cfg.Mode == StressMode.Extreme;
            using (var load = new CacheLoad(cfg.Threads, ct, mod, extreme))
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
                        CpuLoadPct = mod?.CurrentLoadPct ?? 100.0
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

        return ResultBuilder.Build(StressKind.Cache, sw.Elapsed, errors, samples, stoppedByTemp, 0, "",
            mode: cfg.Mode, loadType: cfg.LoadType);
    }

    private sealed class CacheLoad : IDisposable
    {
        private readonly Thread[] _threads;
        private readonly CancellationToken _ct;
        private readonly StressLoadModulator? _modulator;
        private readonly int _chunkAccesses;
        private volatile bool _stop;
        private int _errors;

        public int Errors => Volatile.Read(ref _errors);

        public CacheLoad(int threads, CancellationToken ct, StressLoadModulator? modulator = null, bool extreme = false)
        {
            _ct = ct;
            _modulator = modulator;
            _chunkAccesses = extreme ? ChunkAccesses * 2 : ChunkAccesses; // Extreme: чанк ×2 между сверками
            int count = threads <= 0 ? Environment.ProcessorCount : threads;
            count = Math.Clamp(count, 1, 256);
            _threads = new Thread[count];
            for (int i = 0; i < count; i++)
            {
                int index = i;
                var t = new Thread(() => Worker(index))
                {
                    IsBackground = true,
                    Name = $"AIO-ST CPU cache stress {index}"
                };
                if (extreme)
                {
                    try { t.Priority = ThreadPriority.Highest; } catch { }
                }
                _threads[i] = t;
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
                byte[] l1 = new byte[L1Size];
                byte[] l2 = new byte[L2Size];
                int seed = 211 + index * 13;

                InitBuffers(l1, l2, seed);
                ulong expected = ComputeChunk(l1, l2, seed, _chunkAccesses);

                while (!_stop && !_ct.IsCancellationRequested)
                {
                    _modulator?.Throttle(_ct);
                    if (_stop || _ct.IsCancellationRequested) break;
                    InitBuffers(l1, l2, seed);
                    ulong sum = ComputeChunk(l1, l2, seed, _chunkAccesses);
                    if (sum != expected) Interlocked.Increment(ref _errors);
                }
            }
            catch
            {
                Interlocked.Increment(ref _errors);
            }
        }

        private static void InitBuffers(byte[] l1, byte[] l2, int seed)
        {
            for (int i = 0; i < l1.Length; i++) l1[i] = (byte)(i * 31 + seed);
            for (int i = 0; i < l2.Length; i++) l2[i] = (byte)(i * 17 + seed * 3 + 1);
        }

        private static ulong ComputeChunk(byte[] l1, byte[] l2, int seed, int accesses)
        {
            uint rng = unchecked((uint)seed * 2654435761u + 1u);
            if (rng == 0) rng = 1u;
            ulong sum = 0;
            int l1Mask = l1.Length - 1;
            int l2Mask = l2.Length - 1;

            for (int i = 0; i < accesses; i++)
            {
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;

                if ((rng & 1u) == 0)
                {
                    int idx = (int)(rng & (uint)l1Mask);
                    byte v = l1[idx];
                    v = unchecked((byte)(v * 5 + 3));
                    l1[idx] = v;
                    sum += v;
                }
                else
                {
                    int idx = (int)((rng >> 8) & (uint)l2Mask);
                    byte v = l2[idx];
                    v = unchecked((byte)(v * 7 + 1));
                    l2[idx] = v;
                    sum += v;
                }
            }
            return sum;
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
