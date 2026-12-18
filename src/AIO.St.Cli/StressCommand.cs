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
        return StressKindParser.TryParse(text, out kind);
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

        if (map.Has("scenarios"))
        {
            map.RejectUnknown("scenarios");
            map.ExpectFlag("scenarios");
            if (map.Positional.Count > 0)
            {
                map.Errors.Add($"лишний аргумент '{map.Positional[0]}'");
            }
            if (map.Errors.Count > 0)
            {
                return Cli.UsageError(map);
            }
            return RunScenarioList();
        }

        if (map.Has("scenario"))
        {
            return RunScenarioCommand(map);
        }

        map.RejectUnknown("kind", "seconds", "threads", "max-temp", "instr", "json", "mode", "load",
            "thread-mode", "start-cycle", "cycle-seconds", "dataset");
        map.ExpectFlag("json");

        var kindText = map.GetString("kind") ?? "cpu";
        if (!TryParseKind(kindText, out var kind))
        {
            map.Errors.Add($"параметр '--kind': неизвестный вид '{kindText}' (допустимо: cpu | cpurem | memory | gpu | gpucompute | gpud3d11 | vram | disk | power | network | integer | cache | linpack | diskread | diskwrite | diskrandom | diskmix | gpuvariable | gpuadaptive | all)");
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

        StressMode mode = StressMode.Normal;
        if (map.Has("mode"))
        {
            var raw = map.GetString("mode");
            if (raw != null && !StressModeParser.TryParse(raw, out mode))
            {
                map.Errors.Add($"параметр '--mode': неизвестный режим '{raw}' (допустимо: normal | extreme)");
            }
        }

        StressLoadType loadType = StressLoadType.Steady;
        if (map.Has("load"))
        {
            var raw = map.GetString("load");
            if (raw != null && !StressLoadTypeParser.TryParse(raw, out loadType))
            {
                map.Errors.Add($"параметр '--load': неизвестный тип нагрузки '{raw}' (допустимо: steady | variable)");
            }
        }

        StressThreadMode threadMode = StressThreadMode.Auto;
        if (map.Has("thread-mode"))
        {
            var raw = map.GetString("thread-mode");
            if (raw != null && !StressThreadModeParser.TryParse(raw, out threadMode))
            {
                map.Errors.Add($"параметр '--thread-mode': неизвестный режим '{raw}' (допустимо: auto | fixed | cycle)");
            }
        }

        StressDataSet dataSet = StressDataSet.Large;
        if (map.Has("dataset"))
        {
            var raw = map.GetString("dataset");
            if (raw != null && !StressDataSetParser.TryParse(raw, out dataSet))
            {
                map.Errors.Add($"параметр '--dataset': неизвестный набор '{raw}' (допустимо: small | medium | large)");
            }
        }

        var startCycle = map.GetInt("start-cycle", 0, 1023) ?? 0;
        var cycleSeconds = map.GetInt("cycle-seconds", 1, 86400) ?? 60;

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
            Mode = mode,
            LoadType = loadType,
            ThreadMode = threadMode,
            StartCycle = startCycle,
            CycleSeconds = cycleSeconds,
            DataSet = dataSet,
        };
        if (threads.HasValue)
        {
            config.Threads = threads.Value;
            if (threadMode == StressThreadMode.Fixed)
            {
                config.FixedThreads = threads.Value;
            }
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
                                  ThreadsText(config) +
                                  ", макс. температура: " + (config.MaxTemperatureC > 0 ? config.MaxTemperatureC.ToString("0.#", CultureInfo.InvariantCulture) + "°C" : "без лимита") +
                                  ", набор инструкций: " + config.InstructionSet +
                                  ", режим: " + config.Mode + ", нагрузка: " + config.LoadType +
                                  ", потоки-режим: " + config.ThreadMode +
                                  ", dataset: " + config.DataSet +
                                  (config.ThreadMode == StressThreadMode.CoreCycling
                                      ? ", старт ядро: " + config.StartCycle.ToString(CultureInfo.InvariantCulture) +
                                        ", смена каждые " + config.CycleSeconds.ToString(CultureInfo.InvariantCulture) + " с"
                                      : ""));
                Console.WriteLine("Ctrl+C — досрочная остановка.");
            }

            var runner = new StressTestRunner(sensors!);

            if (config.Kind == StressKind.All)
            {
                return RunExpress(json, seconds, config, runner);
            }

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

    private static readonly StressKind[] ExpressKinds =
    {
        StressKind.Cpu, StressKind.Memory, StressKind.Gpu, StressKind.Disk
    };

    /// <summary>Режим «всё сразу»: последовательно CPU → RAM → GPU → диск,
    /// каждому виду max(4 с, seconds/4); по строке итога на вид + общая сводка.</summary>
    private static int RunExpress(bool json, double seconds, StressConfig baseConfig, StressTestRunner runner)
    {
        double perKind = Math.Max(4.0, seconds / ExpressKinds.Length);

        if (!json)
        {
            Console.WriteLine("Режим «всё сразу»: " + ExpressKinds.Length.ToString(CultureInfo.InvariantCulture) +
                              " вида по " + perKind.ToString("0.##", CultureInfo.InvariantCulture) + " с (CPU → RAM → GPU → диск).");
        }

        var results = new List<StressResult>();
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
        try
        {
            for (int i = 0; i < ExpressKinds.Length; i++)
            {
                if (cts.Token.IsCancellationRequested)
                {
                    break;
                }

                var k = ExpressKinds[i];
                var cfg = new StressConfig
                {
                    Kind = k,
                    Duration = TimeSpan.FromSeconds(perKind),
                    InstructionSet = baseConfig.InstructionSet,
                    Threads = baseConfig.Threads,
                    MaxTemperatureC = baseConfig.MaxTemperatureC,
                    Mode = baseConfig.Mode,
                    LoadType = baseConfig.LoadType,
                    ThreadMode = baseConfig.ThreadMode,
                    FixedThreads = baseConfig.FixedThreads,
                    StartCycle = baseConfig.StartCycle,
                    CycleSeconds = baseConfig.CycleSeconds,
                    DataSet = baseConfig.DataSet,
                };

                if (!json)
                {
                    Console.WriteLine();
                    Console.WriteLine("=== [" + (i + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                                      ExpressKinds.Length.ToString(CultureInfo.InvariantCulture) + "] " +
                                      DescribeKind(k) + " — " + perKind.ToString("0.##", CultureInfo.InvariantCulture) + " с ===");
                }

                var progress = new ConsoleProgress(json);
                StressResult? r;
                try
                {
                    r = runner.RunAsync(cfg, progress, cts.Token).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("WARN: " + k + ": " + ex.Message);
                    r = null;
                }
                progress.FlushLine();

                if (r == null)
                {
                    r = new StressResult { Kind = k, Errors = 1, Summary = "стресс-тест не вернул результат" };
                }
                results.Add(r);

                if (!json)
                {
                    Console.WriteLine("Итог " + (i + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                                      ExpressKinds.Length.ToString(CultureInfo.InvariantCulture) + " [" +
                                      DescribeKind(k) + "]: " + Output.Text(r.Summary));
                }
            }
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }

        int totalErrors = 0;
        var parts = new List<string>();
        foreach (var r in results)
        {
            totalErrors += r.Errors;
            parts.Add(DescribeKind(r.Kind) + " — ошибок " + r.Errors.ToString(CultureInfo.InvariantCulture));
        }

        string summary = "Экспресс-стресс: " + results.Count.ToString(CultureInfo.InvariantCulture) +
                         " вида, ошибок " + totalErrors.ToString(CultureInfo.InvariantCulture);

        if (json)
        {
            var kinds = new List<Dictionary<string, object?>>();
            foreach (var r in results)
            {
                kinds.Add(Project(r));
            }
            Console.WriteLine(Cli.ToJson(new Dictionary<string, object?>
            {
                ["mode"] = "all",
                ["perKindSeconds"] = Math.Round(perKind, 3),
                ["totalErrors"] = totalErrors,
                ["summary"] = summary,
                ["kinds"] = kinds,
            }));
        }
        else
        {
            Console.WriteLine();
            Console.WriteLine("--- Сводка ---");
            if (parts.Count > 0)
            {
                Console.WriteLine("Виды: " + string.Join("; ", parts));
            }
            Console.WriteLine(summary);
        }

        return Cli.Ok;
    }

    /// <summary>stress --scenarios: список встроенных сценариев.</summary>
    private static int RunScenarioList()
    {
        Console.WriteLine("Встроенные сценарии стресса:");
        foreach (var s in ScenarioPresets.BuiltIn)
        {
            Console.WriteLine("  " + s.Name + " — " + string.Join(" → ", s.Steps.Select(DescribeStep)));
        }
        Console.WriteLine();
        Console.WriteLine("Запуск: aio-st stress --scenario \"Имя или путь.json\" [--seconds N] [--max-temp C] [--json]");
        return Cli.Ok;
    }

    /// <summary>stress --scenario name|path.json [--seconds N] [--max-temp C] [--json]: шаги последовательно.</summary>
    private static int RunScenarioCommand(ArgMap map)
    {
        map.RejectUnknown("scenario", "seconds", "json", "max-temp");
        map.ExpectFlag("json");

        var scenarioRef = map.GetString("scenario");
        var secondsOverride = map.GetDouble("seconds", 0.5, 86400);
        var maxTemp = map.GetDouble("max-temp", 0, 150);
        if (map.Positional.Count > 0)
        {
            map.Errors.Add($"лишний аргумент '{map.Positional[0]}'");
        }
        if (map.Errors.Count > 0)
        {
            return Cli.UsageError(map);
        }

        var scenario = ScenarioStore.Resolve(scenarioRef);
        if (scenario is null)
        {
            return Cli.Fail(Cli.ArgError,
                $"сценарий '{scenarioRef}' не найден (встроенные: " +
                string.Join(", ", ScenarioPresets.BuiltIn.Select(s => s.Name)) +
                "; сохранённые: " + ScenarioStore.DefaultDirectory + ")" + Environment.NewLine +
                "Подсказка: aio-st stress --scenarios");
        }

        if (scenario.Steps is null || scenario.Steps.Count == 0)
        {
            return Cli.Fail(Cli.ArgError, $"сценарий '{scenario.Name}' не содержит шагов");
        }

        if (secondsOverride.HasValue)
        {
            int sec = Math.Max(1, (int)Math.Round(secondsOverride.Value));
            foreach (var step in scenario.Steps)
            {
                if (step is not null) step.DurationSec = sec;
            }
        }

        var defaults = new StressConfig();
        if (maxTemp.HasValue) defaults.MaxTemperatureC = maxTemp.Value;

        var json = map.Has("json");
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
                Console.WriteLine("AIO-ST stress: сценарий «" + scenario.Name + "» — шагов " +
                                  scenario.Steps.Count.ToString(CultureInfo.InvariantCulture) +
                                  ", всего " + scenario.Steps.Sum(s => s?.DurationSec ?? 0).ToString(CultureInfo.InvariantCulture) + " с");
                foreach (var st in scenario.Steps)
                {
                    Console.WriteLine("  " + DescribeStep(st));
                }
                Console.WriteLine("Ctrl+C — досрочная остановка.");
            }

            var runner = new StressTestRunner(sensors!);
            var scenarioRunner = new ScenarioRunner(runner);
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

            int total = scenario.Steps.Count;
            ConsoleProgress? progress = json ? null : new ConsoleProgress(false);

            Console.CancelKeyPress += handler;
            ScenarioRunSummary summary;
            try
            {
                summary = scenarioRunner.RunAsync(
                    scenario,
                    progress,
                    defaults,
                    stepStarted: (i, count, step) =>
                    {
                        if (json) return;
                        Console.WriteLine();
                        Console.WriteLine("=== [" + (i + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                                          count.ToString(CultureInfo.InvariantCulture) + "] " +
                                          DescribeKind(step.ToConfig(defaults).Kind) + " — " +
                                          step.DurationSec.ToString(CultureInfo.InvariantCulture) + " с (" +
                                          step.Mode + ", " + step.LoadType + ", потоки: " + step.ThreadMode +
                                          ", dataset: " + step.DataSet + ") ===");
                    },
                    stepFinished: (i, stepResult) =>
                    {
                        if (json) return;
                        progress?.FlushLine();
                        Console.WriteLine("Итог " + (i + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                                          total.ToString(CultureInfo.InvariantCulture) + " [" +
                                          DescribeKind(stepResult.Kind) + "]: " + Output.Text(stepResult.Summary) +
                                          (stepResult.Result is not null ? " (ошибок " + stepResult.Result.Errors.ToString(CultureInfo.InvariantCulture) + ")" : ""));
                    },
                    ct: cts.Token).GetAwaiter().GetResult();
            }
            finally
            {
                Console.CancelKeyPress -= handler;
            }

            int totalErrors = summary.TotalErrors;
            string text = "Сценарий «" + scenario.Name + "»: шагов " + summary.Steps.Count.ToString(CultureInfo.InvariantCulture) +
                          ", ошибок " + totalErrors.ToString(CultureInfo.InvariantCulture);

            if (json)
            {
                var steps = new List<Dictionary<string, object?>>();
                foreach (var sr in summary.Steps)
                {
                    steps.Add(new Dictionary<string, object?>
                    {
                        ["index"] = sr.Index,
                        ["kind"] = sr.Step.Kind,
                        ["mode"] = sr.Step.Mode,
                        ["loadType"] = sr.Step.LoadType,
                        ["threadMode"] = sr.Step.ThreadMode,
                        ["dataset"] = sr.Step.DataSet,
                        ["durationSec"] = sr.Step.DurationSec,
                        ["errors"] = sr.Errors,
                        ["summary"] = sr.Summary,
                        ["result"] = sr.Result is not null ? Project(sr.Result) : null,
                    });
                }
                Console.WriteLine(Cli.ToJson(new Dictionary<string, object?>
                {
                    ["scenario"] = scenario.Name,
                    ["cancelled"] = summary.Cancelled,
                    ["totalErrors"] = totalErrors,
                    ["summary"] = text,
                    ["steps"] = steps,
                }));
            }
            else
            {
                Console.WriteLine();
                Console.WriteLine("--- Сводка ---");
                foreach (var sr in summary.Steps)
                {
                    Console.WriteLine("  " + (sr.Index + 1).ToString(CultureInfo.InvariantCulture) + ". " +
                                      DescribeKind(sr.Kind) + " — ошибок " + sr.Errors.ToString(CultureInfo.InvariantCulture) +
                                      (string.IsNullOrEmpty(sr.Error) ? "" : " — " + sr.Error));
                }
                Console.WriteLine(text);
            }

            return Cli.Ok;
        }
        finally
        {
            SafeDispose(sensors);
        }
    }

    private static string DescribeStep(ScenarioStep step)
    {
        if (step is null) return "?";
        StressKindParser.TryParse(step.Kind, out var kind);
        string text = DescribeKind(kind) + " " + step.DurationSec.ToString(CultureInfo.InvariantCulture) + " с";
        if (!string.Equals(step.LoadType, "Steady", StringComparison.OrdinalIgnoreCase))
            text += " (" + step.LoadType + ")";
        if (!string.Equals(step.Mode, "Normal", StringComparison.OrdinalIgnoreCase))
            text += " [" + step.Mode + "]";
        return text;
    }

    private static string ThreadsText(StressConfig config)
    {
        if (config.ThreadMode == StressThreadMode.CoreCycling)
        {
            return "1 (core cycling)";
        }
        if (config.ThreadMode == StressThreadMode.Fixed)
        {
            return config.FixedThreads > 0
                ? config.FixedThreads.ToString(CultureInfo.InvariantCulture) + " (fixed)"
                : "авто (" + Environment.ProcessorCount + ")";
        }
        return config.Threads > 0
            ? config.Threads.ToString(CultureInfo.InvariantCulture)
            : "авто (" + Environment.ProcessorCount + ")";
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
        StressKind.DiskRandom => "диск: random 4K (запись + чтение + сверка)",
        StressKind.DiskMix => "диск: random 4K mix (50/50 чтение/запись)",
        StressKind.GpuCompute => "GPU Compute (вычислительный шейдер OpenGL 4.3)",
        StressKind.GpuD3D11 => "GPU Compute (Direct3D 11 compute shader)",
        StressKind.All => "всё сразу (CPU → RAM → GPU → диск)",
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
            ["stressMode"] = result.Mode.ToString(),
            ["loadType"] = result.LoadType.ToString(),
            ["threadMode"] = result.ThreadMode.ToString(),
            ["dataset"] = result.DataSet.ToString(),
            ["coreCycling"] = result.CoreCycling ?? "",
            ["throttlingDetected"] = result.ThrottlingDetected,
            ["throttlingEvents"] = result.ThrottlingEvents,
            ["throttlingSummary"] = result.ThrottlingSummary ?? "",
            ["summary"] = result.Summary ?? "",
        };
    }

    private static void PrintResult(StressResult result)
    {
        Console.WriteLine();
        Console.WriteLine("--- Результат ---");
        Console.WriteLine("Вид:                    " + result.Kind);
        Console.WriteLine("Режим:                  " + result.Mode + " / нагрузка " + result.LoadType);
        Console.WriteLine("Потоки / Data Set:      " + result.ThreadMode + " / " + result.DataSet);
        if (!string.IsNullOrWhiteSpace(result.CoreCycling))
        {
            Console.WriteLine("Ядра (core cycling):    " + result.CoreCycling);
        }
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
        Console.WriteLine("Троттлинг:              " + FormatThrottling(result));
        Console.WriteLine("Сэмплов:                " + (result.Samples != null ? result.Samples.Count : 0).ToString(CultureInfo.InvariantCulture));
        Console.WriteLine("Итог:                   " + Output.Text(result.Summary));
    }

    /// <summary>Строка CLI про троттлинг: «да — 3 события, ...» или «нет».</summary>
    private static string FormatThrottling(StressResult result)
    {
        if (!result.ThrottlingDetected)
        {
            return "нет";
        }
        string details = (result.ThrottlingSummary ?? "").Trim();
        const string prefix = "троттлинг:";
        if (details.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            details = details.Substring(prefix.Length).TrimStart();
        }
        if (details.Length == 0)
        {
            details = result.ThrottlingEvents.ToString(CultureInfo.InvariantCulture) + " событий";
        }
        return "да — " + details;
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

                if (value.CoreIndex >= 0)
                {
                    line += string.Format(CultureInfo.InvariantCulture, " | ядро {0}", value.CoreIndex);
                }

                Console.WriteLine(line);
            }
        }

        public void FlushLine()
        {
            // Строки печатаются построчно, поэтому сбрасывать нечего.
        }
    }
}
