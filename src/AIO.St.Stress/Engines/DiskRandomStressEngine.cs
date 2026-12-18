using System.Diagnostics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

public enum DiskRandomMode { ReadWriteVerify, Mix }

/// <summary>
/// Стресс случайных 4K-блоков на SSD (аналог OCCT SSD-теста):
/// временный файл ~1 ГБ в %TEMP%, до 4 потоков, запись + чтение + сверка контрольного
/// образца на каждый блок -> счётчик ошибок. Метрика — IOPS (ThroughputAvg).
/// </summary>
public sealed class DiskRandomStressEngine : IStressEngine, IStressErrorCounter
{
    private const int BlockSize = 4096;
    private const long FileSize = 1024L * 1024 * 1024; // ~1 ГБ
    private const int PatternCount = 256;
    private const int MaxThreads = 4;
    private const int ExtremeMaxThreads = 8; // Extreme: до 8 worker-потоков вместо 4
    private const int SampleIntervalMs = 250;
    private const int MaxErrors = 64;

    private readonly DiskRandomMode _mode;
    private int _errorCount;

    public DiskRandomStressEngine(DiskRandomMode mode = DiskRandomMode.ReadWriteVerify) => _mode = mode;

    public StressKind Kind => _mode == DiskRandomMode.Mix ? StressKind.DiskMix : StressKind.DiskRandom;

    public int ErrorCount => Volatile.Read(ref _errorCount);

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        StressKind kind = Kind;
        var samples = new List<StressSample>();
        int errors = 0;
        var sw = Stopwatch.StartNew();
        TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);
        long totalOps = 0;
        string file = "";
        string? failSummary = null;

        file = Path.Combine(Path.GetTempPath(), "aio-st-diskrand.dat");

        byte[][] patterns = BuildPatterns();
        long blockCount = FileSize / BlockSize;

        var mod = StressLoadModulator.Ensure(cfg);
        bool extreme = cfg.Mode == StressMode.Extreme;
        int maxThreads = extreme ? ExtremeMaxThreads : MaxThreads;
        int threadCount = cfg.Threads > 0
            ? Math.Clamp(cfg.Threads, 1, maxThreads)
            : Math.Clamp(Environment.ProcessorCount, 1, maxThreads);

        try
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch { }

            using var fs = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None,
                BlockSize, FileOptions.RandomAccess);
            try { fs.SetLength(FileSize); } catch { }
            sw.Restart();

            long opsCounter = 0;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var handle = fs.SafeFileHandle;

            // Каждый поток работает со своим непересекающимся набором блоков (b % threadCount == worker),
            // поэтому гонок «запись/чтение одного блока» между потоками нет.
            var workers = new Task[threadCount];
            for (int t = 0; t < threadCount; t++)
            {
                int worker = t;
                workers[t] = Task.Run(() =>
                {
                    var rng = new Random(unchecked(0x5EED0000 + worker * 7919 + Environment.TickCount));
                    var buf = new byte[BlockSize];
                    var written = new bool[(int)((blockCount + threadCount - 1) / threadCount)];
                    var zeros = new byte[BlockSize];
                    try
                    {
                        while (!linked.IsCancellationRequested && sw.Elapsed < duration)
                        {
                            if (ct.IsCancellationRequested) break;
                            if (mod != null)
                            {
                                // Variable: 4K-операции идут по duty-cycle модулятора (в паузе поток спит).
                                mod.Throttle(ct);
                                if (ct.IsCancellationRequested || linked.IsCancellationRequested) break;
                            }
                            long b = rng.NextInt64(blockCount);
                            if ((int)(b % threadCount) != worker) b = b - (b % threadCount) + worker;
                            if (b >= blockCount) b -= threadCount;
                            long offset = b * BlockSize;
                            int slot = (int)(b / threadCount);
                            var pattern = patterns[(int)(b & (PatternCount - 1))];

                            bool doWrite = _mode == DiskRandomMode.ReadWriteVerify || (rng.Next(2) == 0);
                            try
                            {
                                if (doWrite)
                                {
                                    RandomAccess.Write(handle, pattern, offset);
                                    written[slot] = true;
                                    // Запись + чтение + сверка только что записанного блока.
                                    int readTotal = 0;
                                    while (readTotal < BlockSize)
                                    {
                                        int n = RandomAccess.Read(handle, buf.AsSpan(readTotal), offset + readTotal);
                                        if (n <= 0) break;
                                        readTotal += n;
                                    }
                                    if (readTotal != BlockSize || !buf.AsSpan().SequenceEqual(pattern))
                                    {
                                        Interlocked.Increment(ref _errorCount);
                                        if (Volatile.Read(ref _errorCount) > MaxErrors)
                                        {
                                            try { linked.Cancel(); } catch { }
                                            break;
                                        }
                                    }
                                }
                                else
                                {
                                    int readTotal = 0;
                                    while (readTotal < BlockSize)
                                    {
                                        int n = RandomAccess.Read(handle, buf.AsSpan(readTotal), offset + readTotal);
                                        if (n <= 0) break;
                                        readTotal += n;
                                    }
                                    if (readTotal != BlockSize)
                                    {
                                        Interlocked.Increment(ref _errorCount);
                                    }
                                    else
                                    {
                                        // Если блок ещё не писали, он должен быть нулевым (SetLength).
                                        var expected = written[slot] ? pattern : zeros;
                                        if (!buf.AsSpan().SequenceEqual(expected))
                                            Interlocked.Increment(ref _errorCount);
                                    }
                                    if (Volatile.Read(ref _errorCount) > MaxErrors)
                                    {
                                        try { linked.Cancel(); } catch { }
                                        break;
                                    }
                                }
                            }
                            catch (IOException)
                            {
                                Interlocked.Increment(ref _errorCount);
                                if (Volatile.Read(ref _errorCount) > MaxErrors)
                                {
                                    try { linked.Cancel(); } catch { }
                                    break;
                                }
                            }
                            catch (UnauthorizedAccessException)
                            {
                                Interlocked.Increment(ref _errorCount);
                                try { linked.Cancel(); } catch { }
                                break;
                            }

                            Interlocked.Increment(ref opsCounter);
                        }
                    }
                    catch (Exception)
                    {
                        Interlocked.Increment(ref _errorCount);
                    }
                });
            }

            double lastSample = 0;
            long lastOps = 0;
            while (!Task.WaitAll(workers, SampleIntervalMs))
            {
                double now = sw.Elapsed.TotalSeconds;
                double dt = Math.Max(0.001, now - lastSample);
                lastSample = now;
                long ops = Volatile.Read(ref opsCounter);
                long delta = ops - lastOps;
                lastOps = ops;

                var s = new StressSample
                {
                    Seconds = now,
                    ThroughputMbps = delta / dt
                };
                samples.Add(s);
                ProgressUtil.Report(progress, s);

                if (ct.IsCancellationRequested || sw.Elapsed >= duration)
                {
                    try { linked.Cancel(); } catch { }
                }
            }
            try { linked.Cancel(); } catch { }
            try { Task.WaitAll(workers); } catch { }

            totalOps = Volatile.Read(ref opsCounter);
            errors = Volatile.Read(ref _errorCount);

            // Если ни одного сэмпла не успели снять (очень короткий тест) — добавим финальный.
            if (samples.Count == 0)
            {
                double elapsed = Math.Max(0.001, sw.Elapsed.TotalSeconds);
                var s = new StressSample
                {
                    Seconds = sw.Elapsed.TotalSeconds,
                    ThroughputMbps = totalOps / elapsed
                };
                samples.Add(s);
                ProgressUtil.Report(progress, s);
            }
        }
        catch (Exception ex)
        {
            errors++;
            Volatile.Write(ref _errorCount, errors);
            if (ex is IOException || ex is UnauthorizedAccessException)
                failSummary = $"Диск: random 4K — накопитель недоступен ({ex.GetType().Name}: {ex.Message})";
            else
                failSummary = $"Диск: random 4K — ошибка ({ex.GetType().Name}: {ex.Message})";
        }
        finally
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (!string.IsNullOrEmpty(file) && File.Exists(file)) File.Delete(file);
                    if (!File.Exists(file)) break;
                }
                catch { }
                try { Thread.Sleep(50); } catch { }
            }
        }

        double avgIops = sw.Elapsed.TotalSeconds > 0.001
            ? totalOps / sw.Elapsed.TotalSeconds
            : 0;
        if (errors == 0) errors = Volatile.Read(ref _errorCount);
        return ResultBuilder.Build(kind, sw.Elapsed, errors, samples, false, avgIops, "IOPS", failSummary,
            mode: cfg.Mode, loadType: cfg.LoadType);
    }

    private static byte[][] BuildPatterns()
    {
        var patterns = new byte[PatternCount][];
        for (int i = 0; i < PatternCount; i++)
        {
            var p = new byte[BlockSize];
            new Random(0x41535400 + i * 104729).NextBytes(p);
            patterns[i] = p;
        }
        return patterns;
    }
}
