using System.Diagnostics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using AIO.St.Stress.Engines;
using AIO.St.Stress.Models;

namespace AIO.St.Stress;

/// <summary>Simple built-in benchmarks (CPU SP/MP, memory copy, disk write/read).</summary>
public sealed class BenchmarkRunner
{
    public BenchmarkResult RunCpuSingle()
    {
        try
        {
            const int iterations = 20_000_000;
            var sw = Stopwatch.StartNew();
            double x = 1.0000001, y = 0.9999999, acc = 0;
            for (int i = 0; i < iterations; i++)
            {
                x = x * 1.0000001 + 0.1;
                y = y * 0.9999999 - 0.1;
                acc += x - y;
            }
            sw.Stop();
            double mops = iterations / sw.Elapsed.TotalSeconds / 1e6;
            return new BenchmarkResult
            {
                Name = "CPU Single-Core",
                Score = Math.Round(mops, 2),
                Unit = "Mops",
                Details = $"20M iterations, sink={acc:0.###}"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = "CPU Single-Core", Unit = "Mops", Details = "Error: " + ex.Message };
        }
    }

    public BenchmarkResult RunCpuMulti()
    {
        try
        {
            const int iterations = 5_000_000;
            int threads = Math.Max(1, Environment.ProcessorCount);
            var sw = Stopwatch.StartNew();
            var tasks = new Task[threads];
            for (int t = 0; t < threads; t++)
            {
                int idx = t;
                tasks[t] = Task.Run(() =>
                {
                    double seed = 1.0 + idx * 0.25;
                    if (Avx2.IsSupported)
                    {
                        Vector256<double> v = Vector256.Create(seed, seed + 1, seed + 2, seed + 3);
                        Vector256<double> mul = Vector256.Create(1.0000001, 0.9999999, 1.0000002, 0.9999998);
                        Vector256<double> add = Vector256.Create(0.1, -0.1, 0.2, -0.2);
                        for (int i = 0; i < iterations; i++) v = Vector256.Add(Vector256.Multiply(v, mul), add);
                        _ = v.GetElement(0);
                    }
                    else
                    {
                        double x = seed;
                        for (int i = 0; i < iterations; i++) x = x * 1.0000001 + 0.1;
                        _ = x;
                    }
                });
            }
            Task.WaitAll(tasks);
            sw.Stop();
            double mops = (double)iterations * threads / sw.Elapsed.TotalSeconds / 1e6;
            return new BenchmarkResult
            {
                Name = "CPU Multi-Core",
                Score = Math.Round(mops, 2),
                Unit = "Mops",
                Details = $"{threads} threads x {iterations} iterations"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = "CPU Multi-Core", Unit = "Mops", Details = "Error: " + ex.Message };
        }
    }

    public BenchmarkResult RunMemory()
    {
        try
        {
            const int size = 64 * 1024 * 1024;
            var src = new byte[size];
            var dst = new byte[size];
            new Random(42).NextBytes(src);
            // warm up
            Buffer.BlockCopy(src, 0, dst, 0, size);
            const int passes = 8;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < passes; i++) Buffer.BlockCopy(src, 0, dst, 0, size);
            sw.Stop();
            double mbps = passes * (double)size / 1_048_576.0 / sw.Elapsed.TotalSeconds;
            return new BenchmarkResult
            {
                Name = "Memory Copy",
                Score = Math.Round(mbps, 1),
                Unit = "MB/s",
                Details = $"{passes} x 64 MB copy"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = "Memory Copy", Unit = "MB/s", Details = "Error: " + ex.Message };
        }
    }

    public BenchmarkResult RunDisk(string path = "")
    {
        string file = "";
        try
        {
            string dir = string.IsNullOrWhiteSpace(path) ? Path.GetTempPath() : path;
            file = Path.Combine(dir, "aio_st_bench.bin");
            const int size = 256 * 1024 * 1024;
            const int chunk = 8 * 1024 * 1024;
            var buf = new byte[chunk];
            new Random(7).NextBytes(buf);
            var sw = Stopwatch.StartNew();
            using (var fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.None))
            {
                for (int written = 0; written < size; written += chunk) fs.Write(buf, 0, chunk);
                fs.Flush(true);
            }
            sw.Stop();
            double writeMbps = size / 1_048_576.0 / Math.Max(0.001, sw.Elapsed.TotalSeconds);

            sw.Restart();
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None, 1 << 20, FileOptions.SequentialScan))
            {
                while (fs.Read(buf, 0, chunk) > 0) { }
            }
            sw.Stop();
            double readMbps = size / 1_048_576.0 / Math.Max(0.001, sw.Elapsed.TotalSeconds);

            return new BenchmarkResult
            {
                Name = "Disk 256 MB",
                Score = Math.Round((writeMbps + readMbps) / 2.0, 1),
                Unit = "MB/s",
                Details = $"write {writeMbps:0.0} MB/s, read {readMbps:0.0} MB/s"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = "Disk 256 MB", Unit = "MB/s", Details = "Error: " + ex.Message };
        }
        finally
        {
            try { if (!string.IsNullOrEmpty(file) && File.Exists(file)) File.Delete(file); } catch { }
        }
    }

    public BenchmarkResult RunGpu()
    {
        const string name = "GPU (OpenGL)";
        try
        {
            var engine = new GpuStressEngine();
            var config = new StressConfig
            {
                Kind = StressKind.Gpu,
                Duration = TimeSpan.FromSeconds(4),
                MaxTemperatureC = 0 // фиксированная длительность: не прерываем по температуре
            };
            var sw = Stopwatch.StartNew();
            var result = engine.Run(config, null!, CancellationToken.None);
            sw.Stop();
            if (result == null)
            {
                return new BenchmarkResult { Name = name, Score = 0, Unit = "fps", Details = "not supported: no result from GPU engine" };
            }

            string summary = result.Summary ?? "";
            bool notSupported = result.Samples.Count == 0 && summary.IndexOf("not supported", StringComparison.OrdinalIgnoreCase) >= 0;
            if (notSupported)
            {
                return new BenchmarkResult
                {
                    Name = name,
                    Score = 0,
                    Unit = "fps",
                    Details = "not supported: " + summary
                };
            }

            double fps = result.ThroughputAvg;
            if (double.IsNaN(fps) || double.IsInfinity(fps)) fps = 0;
            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(fps, 1),
                Unit = "fps",
                Details = $"{result.Duration.TotalSeconds:0.0} s OpenGL, {result.Samples.Count} samples, {result.Errors} errors"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "fps", Details = "not supported: " + ex.Message };
        }
    }

    public List<BenchmarkResult> RunAll()
    {
        var list = new List<BenchmarkResult>();
        try { list.Add(RunCpuSingle()); } catch { }
        try { list.Add(RunCpuMulti()); } catch { }
        try { list.Add(RunMemory()); } catch { }
        try { list.Add(RunDisk()); } catch { }
        try { list.Add(RunGpu()); } catch { }
        return list;
    }
}
