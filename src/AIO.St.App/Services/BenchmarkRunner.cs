using System.Diagnostics;
using System.Runtime.InteropServices;
using AIO.St.Stress.Models;

namespace AIO.St.App.Services;

/// <summary>
/// Simple self-contained benchmark suite: CPU (single/multi), memory copy, disk write/read.
/// All measurements are best-effort and never throw.
/// </summary>
public static class BenchmarkRunner
{
    public static List<BenchmarkResult> RunAll(IProgress<string>? progress = null)
    {
        var results = new List<BenchmarkResult>();

        progress?.Report("CPU single-core");
        results.Add(Safe(() => CpuSingle(), "CPU Single-Core"));

        progress?.Report("CPU multi-core");
        results.Add(Safe(() => CpuMulti(), "CPU Multi-Core"));

        progress?.Report("Memory");
        results.Add(Safe(() => MemoryCopy(), "Memory Copy"));

        progress?.Report("GPU (OpenGL)");
        results.Add(Safe(() => new global::AIO.St.Stress.BenchmarkRunner().RunGpu(), "GPU (OpenGL)"));

        progress?.Report("AES");
        results.Add(Safe(() => new global::AIO.St.Stress.BenchmarkRunner().RunAes(), "AES"));

        progress?.Report("SHA-256");
        results.Add(Safe(() => new global::AIO.St.Stress.BenchmarkRunner().RunSha(), "SHA-256"));

        progress?.Report("Memory Latency");
        results.Add(Safe(() => new global::AIO.St.Stress.BenchmarkRunner().RunMemoryLatency(), "Memory Latency"));

        progress?.Report("Disk write/read");
        results.AddRange(SafeDisk(progress));

        progress?.Report("Disk 4K Random");
        results.Add(Safe(() => new global::AIO.St.Stress.BenchmarkRunner().RunDiskRandom(), "Disk 4K Random"));

        return results;
    }

    private static BenchmarkResult Safe(Func<BenchmarkResult> fn, string name)
    {
        try
        {
            return fn();
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "", Details = "error: " + ex.Message };
        }
    }

    private static List<BenchmarkResult> SafeDisk(IProgress<string>? progress)
    {
        var list = new List<BenchmarkResult>();
        string? path = null;
        try
        {
            var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aio-st-bench");
            System.IO.Directory.CreateDirectory(dir);
            path = System.IO.Path.Combine(dir, "bench.bin");
            var r = DiskWrite(path);
            list.Add(r);
            progress?.Report("Disk read");
            list.Add(DiskRead(path));
        }
        catch (Exception ex)
        {
            list.Add(new BenchmarkResult { Name = "Disk", Score = 0, Unit = "MB/s", Details = "error: " + ex.Message });
        }
        finally
        {
            try { if (path is not null && System.IO.File.Exists(path)) System.IO.File.Delete(path); } catch { }
        }
        return list;
    }

    private static BenchmarkResult CpuSingle()
    {
        const double workSeconds = 1.0;
        long iterations = 0;
        var sw = Stopwatch.StartNew();
        double acc = 1.000001;
        while (sw.Elapsed.TotalSeconds < workSeconds)
        {
            for (int i = 0; i < 10000; i++)
            {
                acc = acc * 1.0000001 + 0.9999999;
                acc = Math.Sqrt(acc * acc + 1.0);
            }
            iterations += 10000;
        }
        sw.Stop();
        double mops = iterations / 1e6 / Math.Max(0.001, sw.Elapsed.TotalSeconds);
        return new BenchmarkResult
        {
            Name = "CPU Single-Core",
            Score = Math.Round(mops, 1),
            Unit = "Mops",
            Details = $"{iterations:N0} ops in {sw.Elapsed.TotalSeconds:0.00} s"
        };
    }

    private static BenchmarkResult CpuMulti()
    {
        const double workSeconds = 1.0;
        int threads = Math.Max(1, Environment.ProcessorCount);
        long total = 0;
        var sw = Stopwatch.StartNew();
        Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, _ =>
        {
            long local = 0;
            double acc = 1.000001 + Environment.CurrentManagedThreadId * 0.0001;
            while (sw.Elapsed.TotalSeconds < workSeconds)
            {
                for (int i = 0; i < 10000; i++)
                {
                    acc = acc * 1.0000001 + 0.9999999;
                    acc = Math.Sqrt(acc * acc + 1.0);
                }
                local += 10000;
            }
            Interlocked.Add(ref total, local);
        });
        sw.Stop();
        double mops = total / 1e6 / Math.Max(0.001, sw.Elapsed.TotalSeconds);
        return new BenchmarkResult
        {
            Name = "CPU Multi-Core",
            Score = Math.Round(mops, 1),
            Unit = "Mops",
            Details = $"{threads} threads, {total:N0} ops in {sw.Elapsed.TotalSeconds:0.00} s"
        };
    }

    private static BenchmarkResult MemoryCopy()
    {
        const int size = 64 * 1024 * 1024;
        var src = new byte[size];
        var dst = new byte[size];
        new Random(1234).NextBytes(src);
        const double workSeconds = 1.0;
        var sw = Stopwatch.StartNew();
        long bytes = 0;
        while (sw.Elapsed.TotalSeconds < workSeconds)
        {
            Buffer.BlockCopy(src, 0, dst, 0, size);
            bytes += size * 2L; // read + write
        }
        sw.Stop();
        double mbps = bytes / (1024.0 * 1024.0) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
        return new BenchmarkResult
        {
            Name = "Memory Copy",
            Score = Math.Round(mbps, 1),
            Unit = "MB/s",
            Details = $"64 MB block copy, {sw.Elapsed.TotalSeconds:0.00} s"
        };
    }

    private const int DiskSizeMb = 256;

    private static BenchmarkResult DiskWrite(string path)
    {
        const int chunk = 4 * 1024 * 1024;
        var buffer = new byte[chunk];
        new Random(42).NextBytes(buffer);
        var sw = Stopwatch.StartNew();
        using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write,
                   System.IO.FileShare.None, 1 << 20, System.IO.FileOptions.WriteThrough))
        {
            for (int written = 0; written < DiskSizeMb; written += 4)
                fs.Write(buffer, 0, chunk);
            fs.Flush(true);
        }
        sw.Stop();
        double mbps = DiskSizeMb / Math.Max(0.001, sw.Elapsed.TotalSeconds);
        return new BenchmarkResult
        {
            Name = "Disk Write (256 MB)",
            Score = Math.Round(mbps, 1),
            Unit = "MB/s",
            Details = $"{DiskSizeMb} MB in {sw.Elapsed.TotalSeconds:0.00} s"
        };
    }

    private static BenchmarkResult DiskRead(string path)
    {
        const int chunk = 4 * 1024 * 1024;
        var buffer = new byte[chunk];
        var sw = Stopwatch.StartNew();
        long total = 0;
        using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read,
                   System.IO.FileShare.None, 1 << 20, System.IO.FileOptions.SequentialScan))
        {
            int n;
            while ((n = fs.Read(buffer, 0, chunk)) > 0) total += n;
        }
        sw.Stop();
        double mb = total / (1024.0 * 1024.0);
        double mbps = mb / Math.Max(0.001, sw.Elapsed.TotalSeconds);
        return new BenchmarkResult
        {
            Name = "Disk Read (256 MB)",
            Score = Math.Round(mbps, 1),
            Unit = "MB/s",
            Details = $"{mb:0} MB in {sw.Elapsed.TotalSeconds:0.00} s"
        };
    }
}
