using AIO.St.Stress.Models;

namespace AIO.St.Stress;

/// <summary>Результат одного шага сценария.</summary>
public sealed class ScenarioStepResult
{
    public int Index { get; set; }
    public ScenarioStep Step { get; set; } = new();
    public StressResult? Result { get; set; }
    public string Error { get; set; } = string.Empty;

    public int Errors => !string.IsNullOrEmpty(Error) ? Math.Max(1, Result?.Errors ?? 0) : (Result?.Errors ?? 0);
    public string Summary => string.IsNullOrEmpty(Error) ? (Result?.Summary ?? string.Empty) : Error;
    public StressKind Kind => Result?.Kind ?? (StressKindParser.TryParse(Step.Kind, out var k) ? k : StressKind.Cpu);
}

/// <summary>Итог прогона сценария целиком.</summary>
public sealed class ScenarioRunSummary
{
    public string ScenarioName { get; set; } = string.Empty;
    public List<ScenarioStepResult> Steps { get; } = new();
    public bool Cancelled { get; set; }
    public int TotalErrors => Steps.Sum(s => s.Errors);
}

/// <summary>Последовательный прогон шагов сценария через StressTestRunner.</summary>
public sealed class ScenarioRunner
{
    private readonly StressTestRunner _runner;

    public ScenarioRunner(StressTestRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
    }

    /// <summary>
    /// Выполняет шаги по порядку. Исключения движка/раннера не выбрасываются наружу —
    /// шаг получает Error и прогон продолжается (если не отменён).
    /// </summary>
    public async Task<ScenarioRunSummary> RunAsync(
        Scenario scenario,
        IProgress<StressSample>? progress = null,
        StressConfig? defaults = null,
        Action<int, int, ScenarioStep>? stepStarted = null,
        Action<int, ScenarioStepResult>? stepFinished = null,
        CancellationToken ct = default)
    {
        var summary = new ScenarioRunSummary { ScenarioName = scenario?.Name ?? string.Empty };
        if (scenario?.Steps is null || scenario.Steps.Count == 0)
            return summary;

        int count = scenario.Steps.Count;
        var supported = StressTestRunner.SupportedKinds;

        for (int i = 0; i < count; i++)
        {
            if (ct.IsCancellationRequested)
            {
                summary.Cancelled = true;
                break;
            }

            var step = scenario.Steps[i] ?? new ScenarioStep();
            var stepResult = new ScenarioStepResult { Index = i, Step = step };

            if (!StressKindParser.TryParse(step.Kind, out var kind) || !supported.Contains(kind))
            {
                stepResult.Error = $"неизвестный вид '{step.Kind}'";
                summary.Steps.Add(stepResult);
                try { stepFinished?.Invoke(i, stepResult); } catch { }
                continue;
            }

            try
            {
                stepStarted?.Invoke(i, count, step);
            }
            catch { }

            try
            {
                var cfg = step.ToConfig(defaults);
                var result = await _runner.RunAsync(cfg, progress!, ct).ConfigureAwait(false);
                stepResult.Result = result;
                if (result is null) stepResult.Error = "стресс-тест не вернул результат";
            }
            catch (OperationCanceledException)
            {
                stepResult.Error = "отменено";
                summary.Cancelled = true;
            }
            catch (Exception ex)
            {
                stepResult.Error = ex.Message;
            }

            summary.Steps.Add(stepResult);
            try { stepFinished?.Invoke(i, stepResult); } catch { }

            if (summary.Cancelled || ct.IsCancellationRequested)
            {
                summary.Cancelled = true;
                break;
            }
        }

        return summary;
    }
}
