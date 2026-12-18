using System.Diagnostics;
using System.IO.Compression;
using AIO.St.Stress.Models;

namespace AIO.St.Stress.Benchmarks;

/// <summary>
/// ZLib benchmark: compress + decompress a 32 MB buffer with <see cref="ZLibStream"/>
/// (System.IO.Compression) and report combined throughput in MB/s.
/// </summary>
public sealed class ZLibBenchmark
{
    public BenchmarkResult Run()
    {
        const string name = "ZLib";
        try
        {
            const int size = 32 * 1024 * 1024;
            var data = new byte[size];
            new Random(17).NextBytes(data);
            // Zero half of the 1 KB blocks so the buffer is semi-compressible (ratio ~0.5).
            for (int off = 0; off < size; off += 2048) Array.Clear(data, off, 1024);

            var compressed = new MemoryStream(size / 2);
            var verify = new byte[size];

            const double minSeconds = 0.75;
            const double maxSeconds = 4.0;
            int passes = 0;
            long compressedBytes = 0;
            double compressSeconds = 0;
            double decompressSeconds = 0;

            var sw = Stopwatch.StartNew();
            do
            {
                compressed.SetLength(0);
                compressed.Position = 0;

                var csw = Stopwatch.StartNew();
                using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                {
                    z.Write(data, 0, size);
                }
                csw.Stop();
                compressSeconds += csw.Elapsed.TotalSeconds;

                compressed.Position = 0;
                int total = 0;
                var dsw = Stopwatch.StartNew();
                using (var z = new ZLibStream(compressed, CompressionMode.Decompress, leaveOpen: true))
                {
                    int n;
                    while (total < size && (n = z.Read(verify, total, size - total)) > 0)
                    {
                        total += n;
                    }
                }
                dsw.Stop();
                decompressSeconds += dsw.Elapsed.TotalSeconds;

                if (total != size)
                {
                    throw new InvalidOperationException($"roundtrip size mismatch: {total} != {size}");
                }
                // Spot-check the decompressed payload.
                if (!data.AsSpan(0, 4096).SequenceEqual(verify.AsSpan(0, 4096))
                    || !data.AsSpan(size / 2, 4096).SequenceEqual(verify.AsSpan(size / 2, 4096))
                    || !data.AsSpan(size - 4096, 4096).SequenceEqual(verify.AsSpan(size - 4096, 4096)))
                {
                    throw new InvalidOperationException("roundtrip data mismatch");
                }

                compressedBytes += compressed.Length;
                passes++;
            }
            while (sw.Elapsed.TotalSeconds < minSeconds && sw.Elapsed.TotalSeconds < maxSeconds);
            sw.Stop();

            double elapsed = Math.Max(0.001, sw.Elapsed.TotalSeconds);
            double totalMb = passes * 2.0 * size / 1_048_576.0; // compress input + decompress output
            double mbps = totalMb / elapsed;
            double compMbps = passes * (double)size / 1_048_576.0 / Math.Max(0.001, compressSeconds);
            double decompMbps = passes * (double)size / 1_048_576.0 / Math.Max(0.001, decompressSeconds);
            double ratio = compressedBytes / Math.Max(1.0, passes * (double)size);

            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(mbps, 1),
                Unit = "MB/s",
                Details = $"32 MB, {passes} passes, compress {compMbps:0.0} MB/s, decompress {decompMbps:0.0} MB/s, ratio {ratio:0.000}"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "MB/s", Details = "Error: " + ex.Message };
        }
    }
}
