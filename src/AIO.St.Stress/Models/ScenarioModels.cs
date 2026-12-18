using System.Text.Json.Serialization;

namespace AIO.St.Stress.Models;

/// <summary>Один шаг сценария стресса: вид нагрузки + параметры прогона.</summary>
public sealed class ScenarioStep
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "Cpu";
    [JsonPropertyName("mode")] public string Mode { get; set; } = "Normal";
    [JsonPropertyName("loadType")] public string LoadType { get; set; } = "Steady";
    [JsonPropertyName("threadMode")] public string ThreadMode { get; set; } = "Auto";
    [JsonPropertyName("fixedThreads")] public int FixedThreads { get; set; }
    [JsonPropertyName("startCycle")] public int StartCycle { get; set; }
    [JsonPropertyName("cycleSeconds")] public int CycleSeconds { get; set; } = 60;
    [JsonPropertyName("dataSet")] public string DataSet { get; set; } = "Large";
    [JsonPropertyName("durationSec")] public int DurationSec { get; set; } = 60;

    /// <summary>Преобразует шаг в конфиг StressTestRunner; лимиты температуры/остановку можно взять из defaults.</summary>
    public StressConfig ToConfig(StressConfig? defaults = null)
    {
        StressKindParser.TryParse(Kind, out var kind);
        StressModeParser.TryParse(Mode, out var mode);
        StressLoadTypeParser.TryParse(LoadType, out var loadType);
        StressThreadModeParser.TryParse(ThreadMode, out var threadMode);
        StressDataSetParser.TryParse(DataSet, out var dataSet);

        int duration = Math.Clamp(DurationSec <= 0 ? 60 : DurationSec, 1, 86400);
        int fixedThreads = Math.Max(0, FixedThreads);

        var cfg = new StressConfig
        {
            Kind = kind,
            Duration = TimeSpan.FromSeconds(duration),
            Mode = mode,
            LoadType = loadType,
            ThreadMode = threadMode,
            FixedThreads = fixedThreads,
            Threads = fixedThreads,
            StartCycle = Math.Max(0, StartCycle),
            CycleSeconds = CycleSeconds > 0 ? CycleSeconds : 60,
            DataSet = dataSet,
        };

        if (defaults is not null)
        {
            cfg.MaxTemperatureC = defaults.MaxTemperatureC;
            cfg.MaxGpuTemperatureC = defaults.MaxGpuTemperatureC;
            cfg.StopOnFirstError = defaults.StopOnFirstError;
            cfg.MemoryPercent = defaults.MemoryPercent;
            cfg.DiskPath = defaults.DiskPath;
            cfg.NetworkHost = defaults.NetworkHost;
            cfg.InstructionSet = defaults.InstructionSet;
        }

        return cfg;
    }

    public ScenarioStep Clone() => new()
    {
        Kind = Kind,
        Mode = Mode,
        LoadType = LoadType,
        ThreadMode = ThreadMode,
        FixedThreads = FixedThreads,
        StartCycle = StartCycle,
        CycleSeconds = CycleSeconds,
        DataSet = DataSet,
        DurationSec = DurationSec,
    };
}

/// <summary>Сценарий (плейлист) стресса: имя + последовательность шагов.</summary>
public sealed class Scenario
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("steps")] public List<ScenarioStep> Steps { get; set; } = new();

    public Scenario Clone() => new()
    {
        Name = Name,
        Steps = Steps is null ? new List<ScenarioStep>() : Steps.Select(s => s is null ? new ScenarioStep() : s.Clone()).ToList(),
    };

    /// <summary>Проверка, что все шаги ссылаются на поддерживаемые виды нагрузки и имеют корректную длительность.</summary>
    public bool Validate(out string error)
    {
        if (Steps is null || Steps.Count == 0)
        {
            error = "сценарий не содержит шагов";
            return false;
        }

        var supported = StressTestRunner.SupportedKinds;
        for (int i = 0; i < Steps.Count; i++)
        {
            var step = Steps[i];
            if (step is null)
            {
                error = $"шаг {i + 1}: пустой шаг";
                return false;
            }
            if (!StressKindParser.TryParse(step.Kind, out var kind) || !supported.Contains(kind))
            {
                error = $"шаг {i + 1}: неизвестный вид '{step.Kind}'";
                return false;
            }
            if (step.DurationSec < 1 || step.DurationSec > 86400)
            {
                error = $"шаг {i + 1}: недопустимая длительность {step.DurationSec} с";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }
}

/// <summary>Встроенные пресеты сценариев «как в жизни».</summary>
public static class ScenarioPresets
{
    public const string GameName = "Игра";
    public const string RenderName = "Рендер";
    public const string CompileName = "Компиляция";
    public const string MixName = "Стресс-микс";

    private static readonly Scenario[] Presets = BuildPresets();

    /// <summary>Встроенные сценарии (копии; изменения не влияют на статические пресеты).</summary>
    public static IReadOnlyList<Scenario> BuiltIn => Presets.Select(p => p.Clone()).ToList();

    /// <summary>Ищет встроенный пресет по имени (русское имя, англ. алиас или id), без учёта регистра.</summary>
    public static Scenario? Find(string? nameOrAlias)
    {
        var text = (nameOrAlias ?? string.Empty).Trim();
        if (text.Length == 0) return null;

        string norm = text.ToLowerInvariant().Replace('ё', 'е');
        foreach (var p in Presets)
        {
            if (string.Equals(p.Name, text, StringComparison.OrdinalIgnoreCase)) return p.Clone();
        }

        switch (norm)
        {
            case "игра":
            case "game":
                return Presets[0].Clone();
            case "рендер":
            case "render":
                return Presets[1].Clone();
            case "компиляция":
            case "compile":
            case "compilation":
                return Presets[2].Clone();
            case "стресс-микс":
            case "стресс микс":
            case "микс":
            case "mix":
            case "stress-mix":
                return Presets[3].Clone();
            default:
                return null;
        }
    }

    public static string PresetKey(string name) => name switch
    {
        GameName => "scenario_game",
        RenderName => "scenario_render",
        CompileName => "scenario_compile",
        MixName => "scenario_mix",
        _ => "scenario_preset",
    };

    private static Scenario[] BuildPresets() => new[]
    {
        // «Игра»: GPU 3D (900 с) + CPU Variable (900 с).
        new Scenario
        {
            Name = GameName,
            Steps = new List<ScenarioStep>
            {
                new() { Kind = "Gpu", Mode = "Normal", LoadType = "Steady", DurationSec = 900, DataSet = "Large" },
                new() { Kind = "Cpu", Mode = "Normal", LoadType = "Variable", DurationSec = 900, DataSet = "Large" },
            },
        },
        // «Рендер»: CPU Extreme Steady (900 с) + GPU Extreme Steady (900 с).
        new Scenario
        {
            Name = RenderName,
            Steps = new List<ScenarioStep>
            {
                new() { Kind = "Cpu", Mode = "Extreme", LoadType = "Steady", DurationSec = 900, DataSet = "Large" },
                new() { Kind = "Gpu", Mode = "Extreme", LoadType = "Steady", DurationSec = 900, DataSet = "Large" },
            },
        },
        // «Компиляция»: CPU + Memory + DiskRandom 4K, Variable, по 10 мин.
        new Scenario
        {
            Name = CompileName,
            Steps = new List<ScenarioStep>
            {
                new() { Kind = "Cpu", Mode = "Normal", LoadType = "Variable", DurationSec = 600, DataSet = "Small" },
                new() { Kind = "Memory", Mode = "Normal", LoadType = "Variable", DurationSec = 600, DataSet = "Large" },
                new() { Kind = "DiskRandom", Mode = "Normal", LoadType = "Variable", DurationSec = 600, DataSet = "Medium" },
            },
        },
        // «Стресс-микс»: CPU → Memory → GPU → DiskRandom, Variable, по 2 мин.
        new Scenario
        {
            Name = MixName,
            Steps = new List<ScenarioStep>
            {
                new() { Kind = "Cpu", Mode = "Normal", LoadType = "Variable", DurationSec = 120 },
                new() { Kind = "Memory", Mode = "Normal", LoadType = "Variable", DurationSec = 120 },
                new() { Kind = "Gpu", Mode = "Normal", LoadType = "Variable", DurationSec = 120 },
                new() { Kind = "DiskRandom", Mode = "Normal", LoadType = "Variable", DurationSec = 120 },
            },
        },
    };
}
