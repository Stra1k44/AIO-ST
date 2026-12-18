using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AIO.St.Stress;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class ScenariosTests
{
    [Fact]
    public void Scenario_Json_RoundTrip_Preserves_Name_And_Steps()
    {
        var scenario = new Scenario
        {
            Name = "Мой сценарий",
            Steps = new List<ScenarioStep>
            {
                new()
                {
                    Kind = "Cpu", Mode = "Extreme", LoadType = "Variable", ThreadMode = "Fixed",
                    FixedThreads = 4, StartCycle = 1, CycleSeconds = 30, DataSet = "Small", DurationSec = 120
                },
                new()
                {
                    Kind = "DiskRandom", Mode = "Normal", LoadType = "Steady", ThreadMode = "CoreCycling",
                    FixedThreads = 0, StartCycle = 2, CycleSeconds = 45, DataSet = "Medium", DurationSec = 90
                },
            }
        };

        string json = ScenarioStore.Serialize(scenario);
        var back = ScenarioStore.Deserialize(json);

        Assert.NotNull(back);
        Assert.Equal("Мой сценарий", back!.Name);
        Assert.Equal(2, back.Steps.Count);

        var a = back.Steps[0];
        Assert.Equal("Cpu", a.Kind);
        Assert.Equal("Extreme", a.Mode);
        Assert.Equal("Variable", a.LoadType);
        Assert.Equal("Fixed", a.ThreadMode);
        Assert.Equal(4, a.FixedThreads);
        Assert.Equal(1, a.StartCycle);
        Assert.Equal(30, a.CycleSeconds);
        Assert.Equal("Small", a.DataSet);
        Assert.Equal(120, a.DurationSec);

        var b = back.Steps[1];
        Assert.Equal("DiskRandom", b.Kind);
        Assert.Equal("CoreCycling", b.ThreadMode);
        Assert.Equal("Medium", b.DataSet);
        Assert.Equal(90, b.DurationSec);

        Assert.True(back.Validate(out _));
    }

    [Fact]
    public void Scenario_Json_Format_Matches_Contract()
    {
        var scenario = new Scenario
        {
            Name = "Contract",
            Steps = new List<ScenarioStep> { new() { Kind = "Gpu", DurationSec = 60 } }
        };

        string json = ScenarioStore.Serialize(scenario);

        Assert.Contains("\"name\": \"Contract\"", json);
        Assert.Contains("\"steps\"", json);
        foreach (var field in new[] { "\"kind\"", "\"mode\"", "\"loadType\"", "\"threadMode\"", "\"fixedThreads\"",
                     "\"startCycle\"", "\"cycleSeconds\"", "\"dataSet\"", "\"durationSec\"" })
        {
            Assert.Contains(field, json);
        }
    }

    [Fact]
    public void ScenarioStore_Save_Load_Delete_RoundTrip_In_Temp_Dir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "aio-st-scenarios-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var scenario = new Scenario
            {
                Name = "Тест-сценарий",
                Steps = new List<ScenarioStep> { new() { Kind = "Cpu", DurationSec = 30 } }
            };

            string path = ScenarioStore.Save(scenario, dir);
            Assert.True(File.Exists(path));

            var all = ScenarioStore.LoadAll(dir);
            Assert.Single(all);
            Assert.Equal("Тест-сценарий", all[0].Name);

            var resolved = ScenarioStore.Resolve("Тест-сценарий", dir);
            Assert.NotNull(resolved);
            Assert.Equal("Cpu", resolved!.Steps[0].Kind);

            var byPath = ScenarioStore.Resolve(path, dir);
            Assert.NotNull(byPath);
            Assert.Equal("Тест-сценарий", byPath!.Name);

            Assert.True(ScenarioStore.Delete("Тест-сценарий", dir));
            Assert.Empty(ScenarioStore.LoadAll(dir));
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void ScenarioStore_Resolve_Finds_BuiltIn_Preset_By_Name_And_Alias()
    {
        var byName = ScenarioStore.Resolve("Стресс-микс");
        Assert.NotNull(byName);
        Assert.Equal(ScenarioPresets.MixName, byName!.Name);

        var byAlias = ScenarioStore.Resolve("mix");
        Assert.NotNull(byAlias);
        Assert.Equal(ScenarioPresets.MixName, byAlias!.Name);

        Assert.Null(ScenarioStore.Resolve("нет-такого-сценария"));
    }

    [Fact]
    public void Presets_Are_Valid_And_Use_Supported_Kinds()
    {
        var presets = ScenarioPresets.BuiltIn;
        Assert.Equal(4, presets.Count);

        var names = presets.Select(p => p.Name).ToList();
        Assert.Contains(ScenarioPresets.GameName, names);
        Assert.Contains(ScenarioPresets.RenderName, names);
        Assert.Contains(ScenarioPresets.CompileName, names);
        Assert.Contains(ScenarioPresets.MixName, names);

        var supported = StressTestRunner.SupportedKinds;
        foreach (var preset in presets)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Name));
            Assert.True(preset.Steps.Count >= 2, $"Пресет '{preset.Name}' должен содержать несколько шагов");
            Assert.True(preset.Validate(out var error), $"Пресет '{preset.Name}' невалиден: {error}");

            foreach (var step in preset.Steps)
            {
                Assert.True(StressKindParser.TryParse(step.Kind, out var kind), $"Неизвестный вид '{step.Kind}'");
                Assert.Contains(kind, supported);
                Assert.NotEqual(StressKind.All, kind);
                Assert.True(step.DurationSec >= 1);
                Assert.True(StressModeParser.TryParse(step.Mode, out _));
                Assert.True(StressLoadTypeParser.TryParse(step.LoadType, out _));
                Assert.True(StressThreadModeParser.TryParse(step.ThreadMode, out _));
                Assert.True(StressDataSetParser.TryParse(step.DataSet, out _));
            }
        }
    }

    [Fact]
    public void Presets_Have_Expected_Shape()
    {
        var game = ScenarioPresets.Find(ScenarioPresets.GameName)!;
        Assert.Contains(game.Steps, s => s.Kind == "Gpu");
        Assert.Contains(game.Steps, s => s.Kind == "Cpu" && s.LoadType == "Variable");

        var render = ScenarioPresets.Find(ScenarioPresets.RenderName)!;
        Assert.Contains(render.Steps, s => s.Kind == "Cpu" && s.Mode == "Extreme" && s.LoadType == "Steady");
        Assert.Contains(render.Steps, s => s.Kind == "Gpu");

        var compile = ScenarioPresets.Find(ScenarioPresets.CompileName)!;
        Assert.Contains(compile.Steps, s => s.Kind == "Cpu");
        Assert.Contains(compile.Steps, s => s.Kind == "Memory");
        Assert.Contains(compile.Steps, s => s.Kind == "DiskRandom");
        Assert.All(compile.Steps, s => Assert.Equal("Variable", s.LoadType));

        var mix = ScenarioPresets.Find(ScenarioPresets.MixName)!;
        Assert.Equal(new[] { "Cpu", "Memory", "Gpu", "DiskRandom" }, mix.Steps.Select(s => s.Kind).ToArray());
        Assert.All(mix.Steps, s =>
        {
            Assert.Equal("Variable", s.LoadType);
            Assert.Equal(120, s.DurationSec);
        });
    }

    [Fact]
    public void ScenarioStep_ToConfig_Maps_All_Fields()
    {
        var step = new ScenarioStep
        {
            Kind = "Cpu", Mode = "Extreme", LoadType = "Variable", ThreadMode = "Fixed",
            FixedThreads = 3, StartCycle = 2, CycleSeconds = 15, DataSet = "Small", DurationSec = 45
        };
        var defaults = new StressConfig { MaxTemperatureC = 80, MaxGpuTemperatureC = 75, StopOnFirstError = true };

        var cfg = step.ToConfig(defaults);

        Assert.Equal(StressKind.Cpu, cfg.Kind);
        Assert.Equal(StressMode.Extreme, cfg.Mode);
        Assert.Equal(StressLoadType.Variable, cfg.LoadType);
        Assert.Equal(StressThreadMode.Fixed, cfg.ThreadMode);
        Assert.Equal(3, cfg.FixedThreads);
        Assert.Equal(3, cfg.Threads);
        Assert.Equal(2, cfg.StartCycle);
        Assert.Equal(15, cfg.CycleSeconds);
        Assert.Equal(StressDataSet.Small, cfg.DataSet);
        Assert.Equal(TimeSpan.FromSeconds(45), cfg.Duration);
        Assert.Equal(80, cfg.MaxTemperatureC);
        Assert.Equal(75, cfg.MaxGpuTemperatureC);
        Assert.True(cfg.StopOnFirstError);
    }

    [Fact]
    public void Scenario_Validate_Rejects_Empty_And_Unknown_Steps()
    {
        var empty = new Scenario { Name = "empty", Steps = new List<ScenarioStep>() };
        Assert.False(empty.Validate(out _));

        var bad = new Scenario
        {
            Name = "bad",
            Steps = new List<ScenarioStep> { new() { Kind = "nonsense", DurationSec = 10 } }
        };
        Assert.False(bad.Validate(out _));

        var badDuration = new Scenario
        {
            Name = "badDur",
            Steps = new List<ScenarioStep> { new() { Kind = "Cpu", DurationSec = 0 } }
        };
        Assert.False(badDuration.Validate(out _));
    }

    [Fact]
    public async Task ScenarioRunner_Runs_Steps_Sequentially_Without_Throwing()
    {
        var runner = new StressTestRunner(null!);
        var scenarioRunner = new ScenarioRunner(runner);
        var scenario = new Scenario
        {
            Name = "2x2",
            Steps = new List<ScenarioStep>
            {
                new() { Kind = "Cpu", LoadType = "Steady", DurationSec = 2 },
                new() { Kind = "Cpu", LoadType = "Variable", DurationSec = 2 },
            }
        };

        var started = new List<int>();
        var finished = new List<int>();
        var ex = await Record.ExceptionAsync(async () =>
        {
            var summary = await scenarioRunner.RunAsync(
                scenario,
                progress: null,
                defaults: new StressConfig { MaxTemperatureC = 0 },
                stepStarted: (i, count, step) => started.Add(i),
                stepFinished: (i, result) => finished.Add(i),
                ct: CancellationToken.None);

            Assert.NotNull(summary);
            Assert.Equal("2x2", summary.ScenarioName);
            Assert.Equal(2, summary.Steps.Count);
            Assert.Equal(new[] { 0, 1 }, started.ToArray());
            Assert.Equal(new[] { 0, 1 }, finished.ToArray());
            Assert.All(summary.Steps, s =>
            {
                Assert.NotNull(s.Result);
                Assert.Equal(0, s.Errors);
                Assert.Equal(string.Empty, s.Error);
            });
            Assert.Equal(0, summary.TotalErrors);
        });

        Assert.Null(ex);
    }

    [Fact]
    public async Task ScenarioRunner_Unknown_Kind_Reports_Error_And_Continues()
    {
        var runner = new StressTestRunner(null!);
        var scenarioRunner = new ScenarioRunner(runner);
        var scenario = new Scenario
        {
            Name = "bad+good",
            Steps = new List<ScenarioStep>
            {
                new() { Kind = "nonsense", DurationSec = 1 },
                new() { Kind = "Cpu", DurationSec = 1 },
            }
        };

        var summary = await scenarioRunner.RunAsync(scenario, null, new StressConfig { MaxTemperatureC = 0 });

        Assert.Equal(2, summary.Steps.Count);
        Assert.Equal(1, summary.Steps[0].Errors);
        Assert.NotEmpty(summary.Steps[0].Error);
        Assert.NotNull(summary.Steps[1].Result);
        Assert.Equal(0, summary.Steps[1].Errors);
        Assert.Equal(1, summary.TotalErrors);
    }

    [Fact]
    public async Task ScenarioRunner_Empty_Scenario_Returns_Empty_Summary()
    {
        var runner = new StressTestRunner(null!);
        var scenarioRunner = new ScenarioRunner(runner);

        var summary = await scenarioRunner.RunAsync(new Scenario { Name = "empty" }, null, null, ct: CancellationToken.None);

        Assert.Empty(summary.Steps);
        Assert.Equal(0, summary.TotalErrors);
    }
}
