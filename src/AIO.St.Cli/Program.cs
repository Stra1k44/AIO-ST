using System;
using System.Text;

namespace AIO.St.Cli;

internal static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // Кодировка консоли недоступна (перенаправленный вывод) — не критично.
        }

        try
        {
            return Dispatch(args ?? Array.Empty<string>());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERR: " + ex.Message);
            return Cli.RuntimeError;
        }
    }

    private static int Dispatch(string[] args)
    {
        if (args.Length == 0)
        {
            PrintHelp();
            return Cli.Ok;
        }

        var command = (args[0] ?? string.Empty).Trim().ToLowerInvariant();
        switch (command)
        {
            case "help":
            case "-h":
            case "/?":
            case "--help":
                PrintHelp();
                return Cli.Ok;

            case "info":
                return Guard("info", () => InfoCommands.RunInfo());

            case "sensors":
                return Guard("sensors", () => InfoCommands.RunSensors(args, 1));

            case "smart":
                return Guard("smart", () => InfoCommands.RunSmart(args, 1));

            case "events":
                return Guard("events", () => InfoCommands.RunEvents(args, 1));

            case "stress":
                return Guard("stress", () => StressCommand.Run(args, 1));

            case "report":
                return Guard("report", () => ReportCommand.Run(args, 1));

            case "bench":
                return Guard("bench", () => BenchCommand.Run(args, 1));

            default:
                return Cli.Fail(Cli.ArgError, $"неизвестная команда '{args[0]}'" + Environment.NewLine + "Подсказка: aio-st help");
        }
    }

    private static int Guard(string name, Func<int> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERR: {name}: {ex.Message}");
            return Cli.RuntimeError;
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine(
@"AIO-ST — All-in-One Stress Test (консольный интерфейс)

Использование:
  aio-st <команда> [параметры]

Команды:
  info                                    железо и ОС (HardwareInfo)
  sensors [--json]                        датчики: таблица или JSON
  smart                                   таблица SMART накопителей
  events [--days N]                       ошибки/предупреждения журналов (по умолчанию 7 дней)
  stress --kind <вид> [параметры]         стресс-тест
        виды: cpu | cpurem | memory | gpu | gpucompute | gpud3d11 | vram | disk | power | network | integer | cache | linpack | diskread | diskwrite | diskrandom | diskmix | gpuvariable | gpuadaptive | all
        --kind diskrandom  случайные 4K-блоки на SSD (запись + чтение + сверка, до 4 потоков, ~1 ГБ в %TEMP%),
                           метрика — IOPS
        --kind diskmix     случайные 4K-блоки, 50/50 чтение/запись, метрика — IOPS
        --kind gpucompute  нагрузка на вычислительные блоки GPU (OpenGL 4.3 compute shader);
                           если compute-контекст недоступен — fallback на OpenGL-шейдер
        --kind gpud3d11   нагрузка на вычислительные блоки GPU (Direct3D 11 compute shader);
                           если D3D11 недоступен — fallback на OpenGL compute/шейдер
        --kind all         «всё сразу»: последовательно CPU → RAM → GPU → диск,
                           каждому виду max(4 с, --seconds/4), затем общая сводка
        --seconds N        длительность, сек (по умолчанию 60)
        --threads N        число потоков (0 = по числу логических ядер); для --thread-mode fixed — явное число
        --thread-mode M    auto | fixed | cycle (по умолчанию auto); cycle — Core Cycling как в OCCT:
                           один поток на одном логическом ядре, смена ядра каждые --cycle-seconds секунд
        --start-cycle N    стартовое логическое ядро для cycle (по умолчанию 0 — первое ядро)
        --cycle-seconds N  секунд на одно ядро в режиме cycle (по умолчанию 60)
        --dataset <набор>  small | medium | large (по умолчанию large); рабочий набор данных:
                           small ~16–64 КБ (L1), medium ~1–4 МБ (L2/L3), large ~64–256 МБ (RAM)
        --max-temp C       порог остановки по температуре CPU (по умолчанию 90, 0 = без лимита)
        --instr <набор>    auto | sse2 | avx | avx2 | fma (по умолчанию auto)
        --mode <режим>     normal | extreme (по умолчанию normal); extreme — усиленная нагрузка:
                           CPU: чанк ×2 и приоритет потоков Highest; GPU: ×2 работы за dispatch/кадр;
                           диск: несколько IO-потоков (2 потока × 16 МБ, random 4K — до 8 потоков)
        --load <тип>       steady | variable (по умолчанию steady); variable — цикличная нагрузка
                           как Variable в OCCT: цикл 4 с = 3 с 100% → 1 с спад/пауза ~15%
        --json             результат в JSON (поля threadMode, dataset, coreCycling и др.)
  stress --scenario <имя|path.json> [--seconds N] [--max-temp C] [--json]
                                          сценарий (плейлист) стресса: шаги выполняются последовательно,
                                          по строке итога на шаг и общая сводка; --seconds переопределяет
                                          длительность каждого шага; имя ищется среди встроенных пресетов
                                          (Игра, Рендер, Компиляция, Стресс-микс) и сохранённых сценариев
  stress --scenarios                      список встроенных сценариев
  report --out <path> [--stress cpu:60] [--format md|html|json|pdf] [--ai]
  report --compare A.json B.json [--out compare.html]
  report --certificate [--stress cpu:60] --out cert.pdf
                                          собрать отчёт (Hardware, SMART, Events, Stress);
                                          формат: --format или по расширению (.md/.json/.html/.pdf);
                                          --ai — алиас --format md (отчёт для ИИ)
  bench [--what cpu|mem|disk|gpu|aes|sha|latency|rand|zlib|julia|fractal|sinjulia|gpgpu|all]
                                          бенчмарки (по умолчанию все):
                                          cpu, mem, disk, gpu, aes, sha, latency, rand
  help                                    эта справка

Коды возврата: 0 — успех, 1 — ошибка аргументов, 2 — ошибка выполнения.");
    }
}
