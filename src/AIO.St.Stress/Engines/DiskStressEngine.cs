using System.Diagnostics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

public enum DiskStressMode { Combined, Read, Write }

public sealed class DiskStressEngine : IStressEngine
{
    private const int BufferSize = 64 * 1024 * 1024;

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
        string file = "";
        string? failSummary = null;

        try
        {
            string dir = string.IsNullOrWhiteSpace(cfg.DiskPath) ? Environment.CurrentDirectory : cfg.DiskPath!;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch { }

            file = Path.Combine(dir, "stress_io.bin");

            var writeBuf = new byte[BufferSize];
            var readBuf = new byte[BufferSize];
            new Random(12345).NextBytes(writeBuf);

            double lastSample = 0;
            long lastBytes = 0;

            using (var fs = OpenStream(file))
            {
                if (_mode == DiskStressMode.Read)
                {
                    // Подготовка: один раз записываем 64 МБ, далее только читаем в цикле.
                    fs.Write(writeBuf, 0, BufferSize);
                    fs.Flush(true);
                    // Подготовка не должна съедать длительность теста чтения.
                    sw.Restart();
                }

                while (sw.Elapsed < duration && !ct.IsCancellationRequested)
                {
                    try
                    {
                        fs.Position = 0;
                        if (_mode == DiskStressMode.Write)
                        {
                            fs.Write(writeBuf, 0, BufferSize);
                            fs.Flush(true);
                            totalBytes += BufferSize;
                        }
                        else if (_mode == DiskStressMode.Read)
                        {
                            int readTotal = 0;
                            while (readTotal < BufferSize)
                            {
                                int n = fs.Read(readBuf, readTotal, BufferSize - readTotal);
                                if (n <= 0) break;
                                readTotal += n;
                            }
                            totalBytes += readTotal;
                            if (readTotal != BufferSize) errors++;
                        }
                        else
                        {
                            fs.Write(writeBuf, 0, BufferSize);
                            fs.Flush(true);
                            totalBytes += BufferSize;

                            fs.Position = 0;
                            int readTotal = 0;
                            while (readTotal < BufferSize)
                            {
                                int n = fs.Read(readBuf, readTotal, BufferSize - readTotal);
                                if (n <= 0) break;
                                readTotal += n;
                            }
                            totalBytes += BufferSize;

                            if (readTotal != BufferSize)
                            {
                                errors++;
                            }
                            else if (!writeBuf.AsSpan().SequenceEqual(readBuf))
                            {
                                errors++;
                            }
                        }
                    }
                    catch (IOException)
                    {
                        errors++;
                        if (errors > 16) break;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        errors++;
                        break;
                    }

                    double now = sw.Elapsed.TotalSeconds;
                    double dt = Math.Max(0.001, now - lastSample);
                    lastSample = now;
                    long delta = totalBytes - lastBytes;
                    lastBytes = totalBytes;

                    var s = new StressSample
                    {
                        Seconds = now,
                        ThroughputMbps = delta / 1_048_576.0 / dt
                    };
                    samples.Add(s);
                    ProgressUtil.Report(progress, s);
                }
            }
        }
        catch (Exception ex)
        {
            errors++;
            failSummary = $"Disk: error ({ex.GetType().Name}: {ex.Message})";
        }
        finally
        {
            try
            {
                if (!string.IsNullOrEmpty(file) && File.Exists(file)) File.Delete(file);
            }
            catch { }
        }

        double avg = sw.Elapsed.TotalSeconds > 0.001
            ? totalBytes / 1_048_576.0 / sw.Elapsed.TotalSeconds
            : 0;
        return ResultBuilder.Build(kind, sw.Elapsed, errors, samples, false, avg, "MB/s", failSummary);
    }

    private FileStream OpenStream(string file)
    {
        return _mode switch
        {
            DiskStressMode.Read => new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None,
                1 << 20, FileOptions.None),
            DiskStressMode.Write => new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None,
                1 << 20, FileOptions.None),
            _ => new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None,
                1 << 20, FileOptions.None)
        };
    }
}
