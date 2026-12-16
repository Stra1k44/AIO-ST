using System.Diagnostics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

public sealed class DiskStressEngine : IStressEngine
{
    private const int BufferSize = 64 * 1024 * 1024;

    public StressKind Kind => StressKind.Disk;

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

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

            using (var fs = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None,
                       1 << 20, FileOptions.None))
            {
                while (sw.Elapsed < duration && !ct.IsCancellationRequested)
                {
                    try
                    {
                        fs.Position = 0;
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
        return ResultBuilder.Build(StressKind.Disk, sw.Elapsed, errors, samples, false, avg, "MB/s", failSummary);
    }
}
