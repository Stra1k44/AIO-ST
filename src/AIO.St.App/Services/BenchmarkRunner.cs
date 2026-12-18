using System.Diagnostics;
using AIO.St.Stress.Models;

namespace AIO.St.App.Services;

/// <summary>Descriptor of one selectable benchmark test (key, short checkbox label, result name).</summary>
public sealed record BenchmarkTestInfo(string Key, string ShortTitle, string ResultName);

/// <summary>
/// Simple self-contained benchmark suite: CPU (single/multi), memory copy/latency, disk write/read/4K,
/// GPU (OpenGL), AES, SHA-256. All measurements are best-effort and never throw.
/// </summary>
public static class BenchmarkRunner
{
    /// <summary>Canonical order of all tests; RunAll runs every key in this order.</summary>
    public static IReadOnlyList<BenchmarkTestInfo> Catalog { get; } = new[]
    {
        new BenchmarkTestInfo("cpu-single", "CPU Single", "CPU Single-Core"),
        new BenchmarkTestInfo("cpu-multi", "CPU Multi", "CPU Multi-Core"),
        new BenchmarkTestInfo("memory-copy", "Память", "Memory Copy"),
        new BenchmarkTestInfo("disk-write", "Диск запись", "Disk Write (256 MB)"),
        new BenchmarkTestInfo("disk-read", "Диск чтение", "Disk Read (256 MB)"),
        new BenchmarkTestInfo("gpu", "GPU", "GPU (OpenGL)"),
        new BenchmarkTestInfo("aes", "AES", "AES"),
        new BenchmarkTestInfo("sha", "SHA-256", "SHA-256"),
        new BenchmarkTestInfo("mem-latency", "Latency", "Memory Latency"),
        new BenchmarkTestInfo("disk-random", "4K Random", "Disk 4K Random"),
        new BenchmarkTestInfo("zlib", "ZLib", "ZLib"),
        new BenchmarkTestInfo("julia", "Julia", "Julia"),
        new BenchmarkTestInfo("fractal", "Fractal", "Fractal"),
        new BenchmarkTestInfo("sinjulia", "SinJulia", "SinJulia"),
        new BenchmarkTestInfo("gpgpu", "GPGPU", "GPGPU"),
    };

    public static List<BenchmarkResult> RunAll(IProgress<string>? progress = null)
        => RunSelected(Catalog.Select(c => c.Key), progress);

    /// <summary>Runs only the tests whose keys are passed, in catalog order.</summary>
    public static List<BenchmarkResult> RunSelected(IEnumerable<string> keys, IProgress<string>? progress = null)
    {
        var results = new List<BenchmarkResult>();
        var want = new HashSet<string>(keys ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        if (want.Count == 0) return results;

        var stress = new global::AIO.St.Stress.BenchmarkRunner();

        string? diskPath = null;
        bool diskPrepared = false;
        bool diskWrote = false;
        string? diskPrepareError = null;

        bool TryPrepareDisk()
        {
            if (diskPrepared) return diskPrepareError is null;
            diskPrepared = true;
            try
            {
                var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aio-st-bench");
                System.IO.Directory.CreateDirectory(dir);
                diskPath = System.IO.Path.Combine(dir, "bench.bin");
            }
            catch (Exception ex)
            {
                diskPrepareError = ex.Message;
            }
            return diskPrepareError is null;
        }

        try
        {
            foreach (var test in Catalog)
            {
                if (!want.Contains(test.Key)) continue;
                switch (test.Key)
                {
                    case "cpu-single":
                        progress?.Report("CPU single-core");
                        results.Add(Safe(() => CpuSingle(), test.ResultName));
                        break;
                    case "cpu-multi":
                        progress?.Report("CPU multi-core");
                        results.Add(Safe(() => CpuMulti(), test.ResultName));
                        break;
                    case "memory-copy":
                        progress?.Report("Memory");
                        results.Add(Safe(() => MemoryCopy(), test.ResultName));
                        break;
                    case "disk-write":
                        if (!TryPrepareDisk())
                            results.Add(ErrorResult(test.ResultName, diskPrepareError ?? "disk unavailable"));
                        else
                        {
                            try
                            {
                                progress?.Report("Disk write");
                                results.Add(DiskWrite(diskPath!));
                                diskWrote = true;
                            }
                            catch (Exception ex)
                            {
                                results.Add(ErrorResult(test.ResultName, ex.Message));
                            }
                        }
                        break;
                    case "disk-read":
                        progress?.Report("Disk read");
                        if (!TryPrepareDisk())
                            results.Add(ErrorResult(test.ResultName, diskPrepareError ?? "disk unavailable"));
                        else
                        {
                            try
                            {
                                // Read-only selection: produce the test file silently first.
                                if (!diskWrote)
                                {
                                    DiskWrite(diskPath!);
                                    diskWrote = true;
                                }
                                results.Add(DiskRead(diskPath!));
                            }
                            catch (Exception ex)
                            {
                                results.Add(ErrorResult(test.ResultName, ex.Message));
                            }
                        }
                        break;
                    case "gpu":
                        progress?.Report("GPU (OpenGL)");
                        results.Add(Safe(() => stress.RunGpu(), test.ResultName));
                        break;
                    case "aes":
                        progress?.Report("AES");
                        results.Add(Safe(() => stress.RunAes(), test.ResultName));
                        break;
                    case "sha":
                        progress?.Report("SHA-256");
                        results.Add(Safe(() => stress.RunSha(), test.ResultName));
                        break;
                    case "mem-latency":
                        progress?.Report("Memory Latency");
                        results.Add(Safe(() => stress.RunMemoryLatency(), test.ResultName));
                        break;
                    case "disk-random":
                        progress?.Report("Disk 4K Random");
                        results.Add(Safe(() => stress.RunDiskRandom(), test.ResultName));
                        break;
                    case "zlib":
                        progress?.Report("ZLib");
                        results.Add(Safe(() => stress.RunZlib(), test.ResultName));
                        break;
                    case "julia":
                        progress?.Report("Julia");
                        results.Add(Safe(() => stress.RunJulia(), test.ResultName));
                        break;
                    case "fractal":
                        progress?.Report("Fractal");
                        results.Add(Safe(() => stress.RunFractal(), test.ResultName));
                        break;
                    case "sinjulia":
                        progress?.Report("SinJulia");
                        results.Add(Safe(() => stress.RunSinJulia(), test.ResultName));
                        break;
                    case "gpgpu":
                        progress?.Report("GPGPU");
                        results.Add(Safe(() => stress.RunGpgpu(), test.ResultName));
                        break;
                }
            }
        }
        finally
        {
            try
            {
                if (diskPath is not null && System.IO.File.Exists(diskPath))
                    System.IO.File.Delete(diskPath);
            }
            catch { }
        }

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
            return ErrorResult(name, ex.Message);
        }
    }

    private static BenchmarkResult ErrorResult(string name, string message) =>
        new BenchmarkResult { Name = name, Score = 0, Unit = "", Details = "error: " + message };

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
