using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;

namespace AIO.St.Cli;

/// <summary>Команда stress: запуск стресс-теста через StressTestRunner.</summary>
internal static class StressCommand
{
    public static bool TryParseKind(string? text, out StressKind kind)
    {
        switch ((text ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "cpu":
                kind = StressKind.Cpu;
                return true;
            case "cpurem":
            case "cpuram":
                kind = StressKind.CpuRam;
                return true;
            case "memory":
            case "mem":
                kind = StressKind.Memory;
                return true;
            case "gpu":
                kind = StressKind.Gpu;
                return true;
            case "vram":
                kind = StressKind.Vram;
                return true;
            case "disk":
                kind = StressKind.Disk;
                return true;
            case "power":
                kind = StressKind.Power;
                return true;
            case "network":
            case "net":
                kind = StressKind.Network;
                return true;
            case "integer":
                kind = StressKind.Integer;
                return true;
            case "cache":
                kind = StressKind.Cache;
                return true;
            case "linpack":
                kind = StressKind.Linpack;
                return true;
            case "gpuvariable":
                kind = StressKind.GpuVariable;
                return true;
            case "gpuadaptive":
                kind = StressKind.GpuAdaptive;
                return true;
            case "diskread":
                kind = StressKind.DiskRead;
                return true;
            case "diskwrite":
                kind = StressKind.DiskWrite;
                return true;
            default:
                kind = StressKind.Cpu;
                return false;
        }
    }

    public static bool TryParseInstructionSet(string? text, out CpuInstructionSet instr)
    {
        switch ((text ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "auto":
                instr = CpuInstructionSet.Auto;
                return true;
            case "sse2":
                instr = CpuInstructionSet.Sse2;
                return true;
            case "avx":
                instr = CpuInstructionSet.Avx;
                return true;
            case "avx2":
                instr = CpuInstructionSet.Avx2;
                return true;
            case "fma":
                instr = CpuInstructionSet.Fma;
                return true;
            default:
                instr = CpuInstructionSet.Auto;
                return false;
        }
    }

    public static int Run(string[] args, int start)
    {
        var map = ArgMap.Parse(args, start);
        map.RejectUnknown("kind", "seconds", "threads", "max-temp", "instr", "json");
        map.ExpectFlag("json");

        var kindText = map.GetString("kind") ?? "cpu";
        if (!TryParseKind(kindText, out var kind))
        {
            map.Errors.Add($"параметр '--kind': неизвестный вид '{kindText}' (допустимо: cpu | cpurem | memory | gpu | vram | disk | power | network | integer | cache | linpack | diskread | diskwrite | gpuvariable | gpuadaptive)");
        }

        var seconds = map.GetDouble("seconds", 0.5, 86400) ?? 60;
        var threads = map.GetInt("threads", 0, 1024);
        var maxTemp = map.GetDouble("max-temp", 0, 150);

        CpuInstructionSet instr = CpuInstructionSet.Auto;
        if (map.Has("instr"))
        {
            var raw = map.GetString("instr");
            if (raw != null)
            {
                if (!TryParseInstructionSet(raw, out instr))
                {
                    map.Errors.Add($"параметр '--instr': неизвестный набор '{raw}' (допустимо: auto | sse2 | avx | avx2 | fma)");
                }
            }
        }

        if (map.Positional.Count > 0)
        {
            map.Errors.Add($"лишний аргумент '{map.Positional[0]}'");
        }

        if (map.Errors.Count > 0)
        {
            return Cli.UsageError(map);
        }

        var json = map.Has("json");

        var config = new StressConfig
        {
            Kind = kind,
            Duration = TimeSpan.FromSeconds(seconds),
            InstructionSet = instr,
        };
        if (threads.HasValue)
        {
            config.Threads = threads.Value;
        }

        if (maxTemp.HasValue)
        {
            config.MaxTemperatureC = maxTemp.Value;
        }

        ISensorService? sensors = null;
        try
        {
            try
            {
                sensors = new SensorService();
                sensors.Open();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("WARN: датчики недоступны: " + ex.Message);
                SafeDispose(sensors);
                sensors = null;
            }

            if (!json)
            {
                Console.WriteLine("AIO-ST stress: " + DescribeKind(config.Kind) + ", " + seconds.ToString("0.###", CultureInfo.InvariantCulture) + " с, потоки: " +
                                  (config.Threads > 0 ? config.Threads.ToString(CultureInfo.InvariantCulture) : "авто (" + Environment.ProcessorCount + ")") +
                                  ", макс. температура: " + (config.MaxTemperatureC > 0 ? config.MaxTemperatureC.ToString("0.#", CultureInfo.InvariantCulture) + "°C" : "без лимита") +
                                  ", набор инструкций: " + config.InstructionSet);
                Console.WriteLine("Ctrl+C — досрочная остановка.");
            }

            var runner = new StressTestRunner(sensors!);
            var progress = new ConsoleProgress(json);

            using var cts = new CancellationTokenSource();
            ConsoleCancelEventHandler handler = (_, e) =>
            {
                e.Cancel = true;
                try
                {
                    cts.Cancel();
                    Console.Error.WriteLine("Отмена по Ctrl+C...");
                }
                catch
                {
                    // Консоль недоступна — игнорируем.
                }
            };

            Console.CancelKeyPress += handler;
            StressResult result;
            try
            {
                result = runner.RunAsync(config, progress, cts.Token).GetAwaiter().GetResult();
            }
            finally
            {
                Console.CancelKeyPress -= handler;
            }

            if (result == null)
            {
                return Cli.Fail(Cli.RuntimeError, "стресс-тест не вернул результат");
            }

            progress.FlushLine();

            if (json)
            {
                Console.WriteLine(Cli.ToJson(Project(result)));
            }
            else
            {
                PrintResult(result);
            }

            return Cli.Ok;
        }
        finally
        {
            SafeDispose(sensors);
        }
    }

    private static void SafeDispose(ISensorService? sensors)
    {
        if (sensors == null)
        {
            return;
        }

        try
        {
            sensors.Dispose();
        }
        catch
        {
            // Освобождение ресурсов датчиков не должно ронять CLI.
        }
    }

    private static string DescribeKind(StressKind kind) => kind switch
    {
        StressKind.Cpu => "CPU",
        StressKind.CpuRam => "CPU + RAM",
        StressKind.Memory => "RAM",
        StressKind.Gpu => "GPU",
        StressKind.Disk => "диск",
        StressKind.Power => "питание (CPU + диск + GPU)",
        StressKind.Network => "сеть",
        StressKind.Integer => "CPU Integer (целочисленный SIMD)",
        StressKind.Cache => "CPU Cache (L1/L2)",
        StressKind.Linpack => "Linpack (LU-факторизация плотной матрицы)",
        StressKind.GpuVariable => "GPU Variable (переменная нагрузка)",
        StressKind.GpuAdaptive => "GPU Adaptive (цель ~60 FPS)",
        StressKind.DiskRead => "диск (чтение)",
        StressKind.DiskWrite => "диск (запись)",
        _ => kind.ToString(),
    };

    private static Dictionary<string, object?> Project(StressResult result)
    {
        return new Dictionary<string, object?>
        {
            ["kind"] = result.Kind.ToString(),
            ["durationSeconds"] = Math.Round(result.Duration.TotalSeconds, 3),
            ["errors"] = result.Errors,
            ["minTempC"] = Math.Round(result.MinTempC, 2),
            ["maxTempC"] = Math.Round(result.MaxTempC, 2),
            ["avgTempC"] = Math.Round(result.AvgTempC, 2),
            ["avgCpuLoadPct"] = Math.Round(result.AvgCpuLoadPct, 2),
            ["avgCpuClockMhz"] = Math.Round(result.AvgCpuClockMhz, 1),
            ["throughputAvg"] = Math.Round(result.ThroughputAvg, 3),
            ["throughputUnit"] = result.ThroughputUnit ?? "",
            ["samples"] = result.Samples != null ? result.Samples.Count : 0,
            ["stoppedByTemperature"] = result.StoppedByTemperature,
            ["summary"] = result.Summary ?? "",
        };
    }

    private static void PrintResult(StressResult result)
    {
        Console.WriteLine();
        Console.WriteLine("--- Результат ---");
        Console.WriteLine("Вид:                    " + result.Kind);
        Console.WriteLine("Длительность:           " + result.Duration.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture));
        Console.WriteLine("Ошибки:                 " + result.Errors.ToString(CultureInfo.InvariantCulture));
        Console.WriteLine("Температура (min/avg/max): " +
                          (result.MaxTempC > 0
                              ? Output.Num(result.MinTempC, "0.#") + " / " +
                                Output.Num(result.AvgTempC, "0.#") + " / " +
                                Output.Num(result.MaxTempC, "0.#") + " °C"
                              : "нет данных (датчики недоступны без прав администратора)"));
        Console.WriteLine("Средняя загрузка CPU:   " + Output.Num(result.AvgCpuLoadPct, "0.#") + " %");
        Console.WriteLine("Средняя частота CPU:    " + (result.AvgCpuClockMhz > 0 ? Output.Num(result.AvgCpuClockMhz, "0") + " MHz" : "нет данных"));
        var unit = string.IsNullOrEmpty(result.ThroughputUnit) ? "" : " " + result.ThroughputUnit;
        Console.WriteLine("Пропускная способность: " + Output.Num(result.ThroughputAvg, "0.##") + unit);
        Console.WriteLine("Остановлен по температуре: " + (result.StoppedByTemperature ? "да" : "нет"));
        Console.WriteLine("Сэмплов:                " + (result.Samples != null ? result.Samples.Count : 0).ToString(CultureInfo.InvariantCulture));
        Console.WriteLine("Итог:                   " + Output.Text(result.Summary));
    }

    /// <summary>Краткий вывод прогресса: одна строка в секунду.</summary>
    private sealed class ConsoleProgress : IProgress<StressSample>
    {
        private readonly bool _silent;
        private readonly object _lock = new();
        private double _lastSeconds = -1;
        private bool _printed;

        public ConsoleProgress(bool silent)
        {
            _silent = silent;
        }

        public void Report(StressSample value)
        {
            if (_silent || value == null)
            {
                return;
            }

            lock (_lock)
            {
                var seconds = value.Seconds;
                if (_printed && seconds - _lastSeconds < 1.0)
                {
                    return;
                }

                _printed = true;
                _lastSeconds = seconds;

                var line = string.Format(
                    CultureInfo.InvariantCulture,
                    "  [{0:hh\\:mm\\:ss}] CPU {1:0.0}% | {2:0.0}°C | {3:0} MHz | {4:0.0} W | GPU {5:0.0}% | {6:0.0}°C | RAM {7:0.0}%",
                    TimeSpan.FromSeconds(seconds),
                    value.CpuLoadPct,
                    value.CpuTempC,
                    value.CpuClockMhz,
                    value.CpuPowerW,
                    value.GpuLoadPct,
                    value.GpuTempC,
                    value.RamUsedPct);

                Console.WriteLine(line);
            }
        }

        public void FlushLine()
        {
            // Строки печатаются построчно, поэтому сбрасывать нечего.
        }
    }
}
