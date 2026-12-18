using System.Diagnostics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using AIO.St.Stress.Benchmarks;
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

    public BenchmarkResult RunAes()
    {
        const string name = "AES";
        try
        {
            const int size = 32 * 1024 * 1024;
            const int chunk = 1024 * 1024; // divisible by AES block size (16)
            var data = new byte[size];
            var output = new byte[size];
            new Random(11).NextBytes(data);

            using var aes = System.Security.Cryptography.Aes.Create();
            aes.KeySize = 256;
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            aes.GenerateKey();
            using var enc = aes.CreateEncryptor();

            // warm up
            enc.TransformBlock(data, 0, chunk, output, 0);

            const double minSeconds = 1.0;
            const double maxSeconds = 4.0;
            int passes = 0;
            var sw = Stopwatch.StartNew();
            do
            {
                for (int off = 0; off < size; off += chunk)
                {
                    enc.TransformBlock(data, off, chunk, output, off);
                }
                passes++;
            }
            while (sw.Elapsed.TotalSeconds < minSeconds && sw.Elapsed.TotalSeconds < maxSeconds);
            sw.Stop();

            double mbps = passes * (double)size / 1_048_576.0 / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(mbps, 1),
                Unit = "MB/s",
                Details = $"AES-256-ECB, {passes} x 32 MB in {sw.Elapsed.TotalSeconds:0.00} s"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "MB/s", Details = "Error: " + ex.Message };
        }
    }

    public BenchmarkResult RunSha()
    {
        const string name = "SHA-256";
        try
        {
            const int size = 16 * 1024 * 1024;
            const int chunk = 1024 * 1024;
            var data = new byte[size];
            new Random(13).NextBytes(data);

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            // warm up
            for (int off = 0; off < size; off += chunk) hash.AppendData(data, off, chunk);
            var digest = hash.GetHashAndReset();

            const double minSeconds = 1.0;
            const double maxSeconds = 4.0;
            int passes = 0;
            var sw = Stopwatch.StartNew();
            do
            {
                for (int off = 0; off < size; off += chunk) hash.AppendData(data, off, chunk);
                digest = hash.GetHashAndReset();
                passes++;
            }
            while (sw.Elapsed.TotalSeconds < minSeconds && sw.Elapsed.TotalSeconds < maxSeconds);
            sw.Stop();

            double mbps = passes * (double)size / 1_048_576.0 / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(mbps, 1),
                Unit = "MB/s",
                Details = $"IncrementalHash, {passes} x 16 MB, digest {Convert.ToHexString(digest.AsSpan(0, 4))}..."
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "MB/s", Details = "Error: " + ex.Message };
        }
    }

    public BenchmarkResult RunMemoryLatency()
    {
        const string name = "Memory Latency";
        try
        {
            // 16M entries x 4 bytes = 64 MB, well beyond a typical CPU cache.
            const int count = 16 * 1024 * 1024;
            var next = new int[count];
            for (int i = 0; i < count; i++) next[i] = i;
            var rng = new Random(42);
            for (int i = count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (next[i], next[j]) = (next[j], next[i]);
            }

            int idx = 0;
            // warm up TLB / caches
            for (int i = 0; i < 500_000; i++) idx = next[idx];

            const long batch = 500_000;
            const double workSeconds = 1.5;
            long steps = 0;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < workSeconds)
            {
                for (int i = 0; i < batch; i++) idx = next[idx];
                steps += batch;
            }
            sw.Stop();

            double ns = sw.Elapsed.TotalNanoseconds / Math.Max(1, steps);
            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(ns, 2),
                Unit = "ns",
                Details = $"pointer chase over 64 MB, {steps:N0} dependent loads, sink={idx}"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "ns", Details = "Error: " + ex.Message };
        }
    }

    public BenchmarkResult RunDiskRandom(string path = "")
    {
        const string name = "Disk 4K Random";
        string file = "";
        try
        {
            string dir = string.IsNullOrWhiteSpace(path) ? Path.GetTempPath() : path;
            file = Path.Combine(dir, $"aio_st_rand_{Guid.NewGuid():N}.bin");
            const int fileSize = 128 * 1024 * 1024;
            const int writeChunk = 4 * 1024 * 1024;
            var wbuf = new byte[writeChunk];
            new Random(7).NextBytes(wbuf);
            using (var fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.None))
            {
                for (int written = 0; written < fileSize; written += writeChunk) fs.Write(wbuf, 0, writeChunk);
            }

            const int block = 4096;
            long blocks = fileSize / block;
            var buf = new byte[block];
            var rng = new Random(99);
            long totalRead = 0;
            int ops = 0;
            var sw = Stopwatch.StartNew();
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None, block, FileOptions.RandomAccess))
            {
                do
                {
                    for (int i = 0; i < 4000; i++)
                    {
                        long offset = rng.NextInt64(blocks) * block;
                        fs.Position = offset;
                        totalRead += fs.Read(buf, 0, block);
                    }
                    ops += 4000;
                }
                while (sw.Elapsed.TotalSeconds < 1.0 && ops < 200000);
            }
            sw.Stop();

            double iops = ops / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(iops, 1),
                Unit = "IOPS",
                Details = $"{ops} random 4K reads in {sw.Elapsed.TotalSeconds:0.00} s, {totalRead / 1_048_576.0:0} MB read"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "IOPS", Details = "Error: " + ex.Message };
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

    public BenchmarkResult RunZlib() => new ZLibBenchmark().Run();

    public BenchmarkResult RunJulia() => new FpuBenchmarks().RunJulia();

    public BenchmarkResult RunFractal() => new FpuBenchmarks().RunFractal();

    public BenchmarkResult RunSinJulia() => new FpuBenchmarks().RunSinJulia();

    public BenchmarkResult RunGpgpu() => new GpgpuBenchmark().Run();

    public List<BenchmarkResult> RunAll()
    {
        var list = new List<BenchmarkResult>();
        try { list.Add(RunCpuSingle()); } catch { }
        try { list.Add(RunCpuMulti()); } catch { }
        try { list.Add(RunMemory()); } catch { }
        try { list.Add(RunMemoryLatency()); } catch { }
        try { list.Add(RunAes()); } catch { }
        try { list.Add(RunSha()); } catch { }
        try { list.Add(RunZlib()); } catch { }
        try { list.Add(RunJulia()); } catch { }
        try { list.Add(RunFractal()); } catch { }
        try { list.Add(RunSinJulia()); } catch { }
        try { list.Add(RunDisk()); } catch { }
        try { list.Add(RunDiskRandom()); } catch { }
        try { list.Add(RunGpu()); } catch { }
        try { list.Add(RunGpgpu()); } catch { }
        return list;
    }
}
