using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AIO.St.Stress;
using AIO.St.Stress.Models;

namespace AIO.St.Cli;

/// <summary>Команда bench: бенчмарки CPU / памяти / диска / GPU (BenchmarkRunner из AIO.St.Stress).</summary>
internal static class BenchCommand
{
    public static int Run(string[] args, int start)
    {
        var map = ArgMap.Parse(args, start);
        map.RejectUnknown("what");
        var what = (map.GetString("what") ?? "all").Trim().ToLowerInvariant();
        if (map.Positional.Count > 0)
        {
            map.Errors.Add($"лишний аргумент '{map.Positional[0]}'");
        }

        if (map.Errors.Count > 0)
        {
            return Cli.UsageError(map);
        }

        if (what == "memory")
        {
            what = "mem";
        }

        if (what == "sha256")
        {
            what = "sha";
        }

        if (what == "random")
        {
            what = "rand";
        }

        if (what != "all" && what != "cpu" && what != "mem" && what != "disk" && what != "gpu"
            && what != "aes" && what != "sha" && what != "latency" && what != "rand"
            && what != "zlib" && what != "julia" && what != "fractal" && what != "sinjulia" && what != "gpgpu")
        {
            return Cli.Fail(Cli.ArgError, $"неизвестный параметр --what '{what}' (допустимо: cpu | mem | disk | gpu | aes | sha | latency | rand | zlib | julia | fractal | sinjulia | gpgpu | all)" + Environment.NewLine + "Подсказка: aio-st help");
        }

        var runner = new BenchmarkRunner();
        var results = new List<BenchmarkResult>();

        switch (what)
        {
            case "cpu":
                results.Add(Safe(runner.RunCpuSingle));
                results.Add(Safe(runner.RunCpuMulti));
                break;
            case "mem":
                results.Add(Safe(runner.RunMemory));
                break;
            case "disk":
                results.Add(Safe(() => runner.RunDisk()));
                break;
            case "gpu":
                results.Add(Safe(runner.RunGpu));
                break;
            case "aes":
                results.Add(Safe(runner.RunAes));
                break;
            case "sha":
                results.Add(Safe(runner.RunSha));
                break;
            case "latency":
                results.Add(Safe(runner.RunMemoryLatency));
                break;
            case "rand":
                results.Add(Safe(() => runner.RunDiskRandom()));
                break;
            case "zlib":
                results.Add(Safe(runner.RunZlib));
                break;
            case "julia":
                results.Add(Safe(runner.RunJulia));
                break;
            case "fractal":
                results.Add(Safe(runner.RunFractal));
                break;
            case "sinjulia":
                results.Add(Safe(runner.RunSinJulia));
                break;
            case "gpgpu":
                results.Add(Safe(runner.RunGpgpu));
                break;
            default:
                try
                {
                    var all = runner.RunAll();
                    if (all != null)
                    {
                        results.AddRange(all);
                    }
                }
                catch (Exception ex)
                {
                    return Cli.Fail(Cli.RuntimeError, "бенчмарк: " + ex.Message);
                }

                break;
        }

        if (results.Count == 0)
        {
            Console.WriteLine("Бенчмарки не вернули результатов.");
            return Cli.Ok;
        }

        var rows = results.Select(r => new[]
        {
            Output.Text(r.Name),
            FormatScore(r.Score),
            Output.Text(r.Unit),
            Output.Text(r.Details),
        }).ToList();

        Output.Table(new[] { "Тест", "Результат", "Ед.", "Детали" }, rows);
        return Cli.Ok;
    }

    private static BenchmarkResult Safe(Func<BenchmarkResult> action)
    {
        try
        {
            return action() ?? new BenchmarkResult { Name = "benchmark", Details = "нет результата" };
        }
        catch (Exception ex)
        {
            return new BenchmarkResult { Name = "benchmark", Details = "ошибка: " + ex.Message };
        }
    }

    private static string FormatScore(double score)
    {
        if (double.IsNaN(score) || double.IsInfinity(score))
        {
            return "-";
        }

        return score >= 100 ? score.ToString("0", CultureInfo.InvariantCulture) : score.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
