using System.Diagnostics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

public enum DiskStressMode { Combined, Read, Write }

/// <summary>
/// Дисковый стресс: последовательные чтение/запись/чтение+сверка блоками (Normal: 1 поток,
/// 64 МБ буфер; Extreme: 2+ потока-потока с отдельными файлами и 16 МБ буферами;
/// Variable: операции не начинаются в фазе паузы модулятора нагрузки).
/// </summary>
public sealed class DiskStressEngine : IStressEngine
{
    private const int BufferSize = 64 * 1024 * 1024;
    private const int ExtremeBufferSize = 16 * 1024 * 1024;
    private const int ExtremeStreams = 2;
    private const int MaxStreams = 8;

    private readonly DiskStressMode _mode;

    public DiskStressEngine(DiskStressMode mode = DiskStressMode.Combined) => _mode = mode;

    public StressKind Kind => _mode switch
    {
        DiskStressMode.Read => StressKind.DiskRead,
        DiskStressMode.Write => StressKind.DiskWrite,
        _ => StressKind.Disk
    };

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        StressKind kind = Kind;
        var samples = new List<StressSample>();
        int errors = 0;
        var sw = Stopwatch.StartNew();
        TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);
        long totalBytes = 0;
        var files = new List<string>();
        string? failSummary = null;

        try
        {
            string dir = string.IsNullOrWhiteSpace(cfg.DiskPath) ? Environment.CurrentDirectory : cfg.DiskPath!;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch { }

            var mod = StressLoadModulator.Ensure(cfg);
            bool extreme = cfg.Mode == StressMode.Extreme;
            // Extreme: несколько параллельных IO-потоков (2 по умолчанию, либо cfg.Threads).
            int streams = extreme ? Math.Clamp(cfg.Threads > 0 ? cfg.Threads : ExtremeStreams, 1, MaxStreams) : 1;
            int bufferSize = streams > 1 ? ExtremeBufferSize : BufferSize;

            var writeBuf = new byte[bufferSize];
            new Random(12345).NextBytes(writeBuf);

            for (int i = 0; i < streams; i++)
                files.Add(Path.Combine(dir, streams == 1 ? "stress_io.bin" : $"stress_io_{i}.bin"));

            if (_mode == DiskStressMode.Read)
            {
                // Подготовка: один раз записываем блок в каждый файл, далее только читаем.
                foreach (var f in files)
                {
                    using var prep = OpenStream(f, create: true);
                    prep.Write(writeBuf, 0, bufferSize);
                    prep.Flush(true);
                }
                // Подготовка не должна съедать длительность теста чтения.
                sw.Restart();
            }

            long bytesCounter = 0;
            int errorCount = 0;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);

            var workers = new Task[streams];
            for (int i = 0; i < streams; i++)
            {
                int index = i;
                string filePath = files[i];
                workers[i] = Task.Run(() =>
                {
                    try
                    {
                        var write = writeBuf; // после инициализации только читается
                        var read = new byte[bufferSize];
                        using var fs = OpenStream(filePath, create: _mode != DiskStressMode.Read);
                        while (!linked.IsCancellationRequested && sw.Elapsed < duration && !ct.IsCancellationRequested)
                        {
                            if (mod != null)
                            {
                                // Variable: крупная операция (блок 16/64 МБ) не начинается в фазе паузы.
                                mod.WaitForActive(ct);
                                if (linked.IsCancellationRequested || ct.IsCancellationRequested) break;
                            }
                            try
                            {
                                fs.Position = 0;
                                if (_mode == DiskStressMode.Write)
                                {
                                    fs.Write(write, 0, bufferSize);
                                    fs.Flush(true);
                                    Interlocked.Add(ref bytesCounter, bufferSize);
                                }
                                else if (_mode == DiskStressMode.Read)
                                {
                                    int readTotal = 0;
                                    while (readTotal < bufferSize)
                                    {
                                        int n = fs.Read(read, readTotal, bufferSize - readTotal);
                                        if (n <= 0) break;
                                        readTotal += n;
                                    }
                                    Interlocked.Add(ref bytesCounter, readTotal);
                                    if (readTotal != bufferSize) Interlocked.Increment(ref errorCount);
                                }
                                else
                                {
                                    fs.Write(write, 0, bufferSize);
                                    fs.Flush(true);
                                    Interlocked.Add(ref bytesCounter, bufferSize);

                                    fs.Position = 0;
                                    int readTotal = 0;
                                    while (readTotal < bufferSize)
                                    {
                                        int n = fs.Read(read, readTotal, bufferSize - readTotal);
                                        if (n <= 0) break;
                                        readTotal += n;
                                    }
                                    Interlocked.Add(ref bytesCounter, bufferSize);

                                    if (readTotal != bufferSize)
                                    {
                                        Interlocked.Increment(ref errorCount);
                                    }
                                    else if (!write.AsSpan().SequenceEqual(read))
                                    {
                                        Interlocked.Increment(ref errorCount);
                                    }
                                }
                            }
                            catch (IOException)
                            {
                                Interlocked.Increment(ref errorCount);
                                if (Volatile.Read(ref errorCount) > 16) break;
                            }
                            catch (UnauthorizedAccessException)
                            {
                                Interlocked.Increment(ref errorCount);
                                break;
                            }
                        }
                    }
                    catch
                    {
                        Interlocked.Increment(ref errorCount);
                    }
                });
            }

            double lastSample = 0;
            long lastBytes = 0;
            while (!Task.WaitAll(workers, 200))
            {
                double now = sw.Elapsed.TotalSeconds;
                double dt = Math.Max(0.001, now - lastSample);
                lastSample = now;
                long bytes = Interlocked.Read(ref bytesCounter);
                long delta = bytes - lastBytes;
                lastBytes = bytes;

                var s = new StressSample
                {
                    Seconds = now,
                    ThroughputMbps = delta / 1_048_576.0 / dt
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

            totalBytes = Interlocked.Read(ref bytesCounter);
            errors = Volatile.Read(ref errorCount);

            if (samples.Count == 0)
            {
                double elapsed = Math.Max(0.001, sw.Elapsed.TotalSeconds);
                var s = new StressSample
                {
                    Seconds = sw.Elapsed.TotalSeconds,
                    ThroughputMbps = totalBytes / 1_048_576.0 / elapsed
                };
                samples.Add(s);
                ProgressUtil.Report(progress, s);
            }
        }
        catch (Exception ex)
        {
            errors++;
            failSummary = $"Disk: error ({ex.GetType().Name}: {ex.Message})";
        }
        finally
        {
            for (int i = 0; i < files.Count; i++)
            {
                try
                {
                    if (!string.IsNullOrEmpty(files[i]) && File.Exists(files[i])) File.Delete(files[i]);
                }
                catch { }
            }
        }

        double avg = sw.Elapsed.TotalSeconds > 0.001
            ? totalBytes / 1_048_576.0 / sw.Elapsed.TotalSeconds
            : 0;
        return ResultBuilder.Build(kind, sw.Elapsed, errors, samples, false, avg, "MB/s", failSummary,
            mode: cfg.Mode, loadType: cfg.LoadType);
    }

    private FileStream OpenStream(string file, bool create)
    {
        return _mode switch
        {
            DiskStressMode.Read => new FileStream(file,
                create ? FileMode.Create : FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                1 << 20, FileOptions.None),
            DiskStressMode.Write => new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None,
                1 << 20, FileOptions.None),
            _ => new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None,
                1 << 20, FileOptions.None)
        };
    }
}
