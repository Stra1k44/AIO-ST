using System.Diagnostics;
using AIO.St.Stress.Models;

namespace AIO.St.Stress.Benchmarks;

/// <summary>
/// FPU benchmarks on double precision: Julia set iteration (x²+c), Mandelbrot-like
/// fractal iteration, and a sin/cos ("SinJulia") iteration. Scores are Mops
/// (million inner iterations per second).
/// </summary>
public sealed class FpuBenchmarks
{
    private const double WorkSeconds = 1.0;

    public BenchmarkResult RunJulia()
    {
        const string name = "Julia";
        try
        {
            const int inner = 256;
            const int pointsPerBatch = 1024;
            const double cr = -0.7269, ci = 0.1889;
            double sink = 0;
            long ops = 0;
            int idx = 0;

            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < WorkSeconds)
            {
                for (int p = 0; p < pointsPerBatch; p++)
                {
                    double zr = -1.2 + 2.4 * ((idx & 63) / 63.0);
                    double zi = -1.2 + 2.4 * (((idx >> 6) & 63) / 63.0);
                    idx++;
                    for (int i = 0; i < inner; i++)
                    {
                        double tr = zr * zr - zi * zi + cr;
                        zi = 2.0 * zr * zi + ci;
                        zr = tr;
                        if ((i & 31) == 31 && !double.IsFinite(zr))
                        {
                            zr = 0;
                            zi = 0;
                        }
                    }
                    sink += zr + zi;
                    if (!(Math.Abs(sink) < 1e6)) sink = 0;
                }
                ops += (long)pointsPerBatch * inner;
            }
            sw.Stop();

            double mops = ops / 1e6 / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(mops, 2),
                Unit = "Mops",
                Details = $"z = z^2 + c (double), {ops:N0} iterations in {sw.Elapsed.TotalSeconds:0.00} s, sink={sink:0.###}"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "Mops", Details = "Error: " + ex.Message };
        }
    }

    public BenchmarkResult RunFractal()
    {
        const string name = "Fractal";
        try
        {
            const int maxIter = 256;
            const int grid = 64;
            const int pointsPerBatch = grid * grid;
            double sink = 0;
            long ops = 0;
            int idx = 0;

            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < WorkSeconds)
            {
                for (int p = 0; p < pointsPerBatch; p++)
                {
                    double cr = -2.0 + 3.0 * ((idx & 63) / 63.0);
                    double ci = -1.5 + 3.0 * (((idx >> 6) & 63) / 63.0);
                    idx++;
                    double zr = 0, zi = 0;
                    int i = 0;
                    for (; i < maxIter; i++)
                    {
                        double tr = zr * zr - zi * zi + cr;
                        zi = 2.0 * zr * zi + ci;
                        zr = tr;
                        if (zr * zr + zi * zi > 4.0)
                        {
                            i++;
                            break;
                        }
                    }
                    ops += i;
                    sink += i;
                }
            }
            sw.Stop();

            double mops = ops / 1e6 / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(mops, 2),
                Unit = "Mops",
                Details = $"Mandelbrot-like 64x64 grid (double), {ops:N0} iterations in {sw.Elapsed.TotalSeconds:0.00} s, sink={sink:0}"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "Mops", Details = "Error: " + ex.Message };
        }
    }

    public BenchmarkResult RunSinJulia()
    {
        const string name = "SinJulia";
        try
        {
            const int inner = 128;
            const int pointsPerBatch = 1024;
            const double cr = -0.4, ci = 0.6;
            double sink = 0;
            long ops = 0;
            int idx = 0;

            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < WorkSeconds)
            {
                for (int p = 0; p < pointsPerBatch; p++)
                {
                    double zr = -2.0 + 4.0 * ((idx & 63) / 63.0);
                    double zi = -2.0 + 4.0 * (((idx >> 6) & 63) / 63.0);
                    idx++;
                    for (int i = 0; i < inner; i++)
                    {
                        double tr = Math.Sin(zr) * Math.Cos(zi) + cr;
                        zi = Math.Cos(zr) * Math.Sin(zi) + ci;
                        zr = tr;
                    }
                    sink += zr + zi;
                    if (!(Math.Abs(sink) < 1e6)) sink = 0;
                }
                ops += (long)pointsPerBatch * inner;
            }
            sw.Stop();

            double mops = ops / 1e6 / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            return new BenchmarkResult
            {
                Name = name,
                Score = Math.Round(mops, 2),
                Unit = "Mops",
                Details = $"sin/cos Julia iteration (double), {ops:N0} iterations in {sw.Elapsed.TotalSeconds:0.00} s, sink={sink:0.###}"
            };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = name, Score = 0, Unit = "Mops", Details = "Error: " + ex.Message };
        }
    }
}
