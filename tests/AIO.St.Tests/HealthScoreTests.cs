using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using Xunit;

namespace AIO.St.Tests;

public class HealthScoreTests
{
    private readonly HealthScoreService _svc = new();

    private static HealthSignal Sig(HealthAxis axis, HealthSeverity severity, string text = "") =>
        new() { Axis = axis, Severity = severity, Text = text };

    private static List<HealthSignal> AllOk() => new()
    {
        Sig(HealthAxis.Smart, HealthSeverity.Ok),
        Sig(HealthAxis.Stress, HealthSeverity.Ok),
        Sig(HealthAxis.Sensors, HealthSeverity.Ok),
        Sig(HealthAxis.Events, HealthSeverity.Ok)
    };

    // ---------------------------------------------------------------- HealthScoreService

    [Fact]
    public void AllOk_Returns100_Excellent()
    {
        var r = _svc.Compute(AllOk());

        Assert.Equal(100, r.Score);
        Assert.Equal(HealthLevel.Excellent, r.Level);
        Assert.Equal(HealthScoreService.ColorExcellent, r.Color);
        Assert.True(r.HasData);
        Assert.Equal(0, r.Warnings);
        Assert.Equal(0, r.Criticals);
        Assert.All(r.Axes.Where(a => a.HasData), a => Assert.Equal(100, a.Score));
    }

    [Fact]
    public void EmptyAndNull_DoNotThrow_Return100()
    {
        var empty = _svc.Compute(new List<HealthSignal>());
        Assert.Equal(100, empty.Score);
        Assert.False(empty.HasData);

        var nullInput = _svc.Compute(null);
        Assert.Equal(100, nullInput.Score);
        Assert.False(nullInput.HasData);
        Assert.Equal(5, nullInput.Axes.Count); // SMART, Stress, Sensors, Events, Battery
        Assert.All(nullInput.Axes, a => Assert.False(a.HasData));

        var withNulls = _svc.Compute(new HealthSignal?[] { null, Sig(HealthAxis.Events, HealthSeverity.Ok), null });
        Assert.Equal(100, withNulls.Score);
        Assert.Equal(1, withNulls.Axis(HealthAxis.Events)!.OkCount);
    }

    [Fact]
    public void Warning_LowersScore_ExactFormula()
    {
        var signals = AllOk();
        signals.Add(Sig(HealthAxis.Smart, HealthSeverity.Warning));

        var r = _svc.Compute(signals);

        // smart = 100 - 15 = 85; weights .25/.25/.20/.15 (sum .85)
        // overall = (0.25*85 + 0.25*100 + 0.20*100 + 0.15*100) / 0.85 = 95.59 -> 96
        Assert.Equal(85, r.Axis(HealthAxis.Smart)!.Score);
        Assert.Equal(96, r.Score);
        Assert.Equal(HealthLevel.Good, r.Level);
        Assert.Equal(HealthScoreService.ColorGood, r.Color);
        Assert.Equal(1, r.Warnings);
        Assert.True(r.Score < 100);
    }

    [Fact]
    public void Critical_LowersScore_AndLevelIsPoor()
    {
        var signals = AllOk();
        signals.Add(Sig(HealthAxis.Smart, HealthSeverity.Critical));

        var r = _svc.Compute(signals);

        // smart = 100 - 40 = 60; overall = (0.25*60 + 25 + 20 + 15) / 0.85 = 88.2 -> 88
        Assert.Equal(60, r.Axis(HealthAxis.Smart)!.Score);
        Assert.Equal(88, r.Score);
        Assert.Equal(HealthLevel.Poor, r.Level);
        Assert.Equal(HealthScoreService.ColorPoor, r.Color);
        Assert.Equal(1, r.Criticals);
    }

    [Fact]
    public void CriticalAndWarning_OnSameAxis_StackAndClamp()
    {
        var r = _svc.Compute(new[]
        {
            Sig(HealthAxis.Sensors, HealthSeverity.Critical),
            Sig(HealthAxis.Sensors, HealthSeverity.Warning)
        });

        Assert.Equal(45, r.Axis(HealthAxis.Sensors)!.Score); // 100 - 40 - 15
        Assert.Equal(HealthLevel.Poor, r.Level);

        var many = _svc.Compute(Enumerable.Range(0, 7).Select(_ => Sig(HealthAxis.Smart, HealthSeverity.Warning)));
        Assert.Equal(0, many.Axis(HealthAxis.Smart)!.Score); // clamped at 0
        Assert.Equal(HealthLevel.Poor, many.Level);          // axis below 50
    }

    [Fact]
    public void Unknown_IsNotPenalized_AndAxisWithoutDataIsExcluded()
    {
        // Events Ok, Sensors only Unknown: sensors must stay 100 with Weight 0, overall stays 100.
        var r = _svc.Compute(new[]
        {
            Sig(HealthAxis.Events, HealthSeverity.Ok),
            Sig(HealthAxis.Sensors, HealthSeverity.Unknown),
            Sig(HealthAxis.Stress, HealthSeverity.Unknown)
        });

        var sensors = r.Axis(HealthAxis.Sensors)!;
        Assert.False(sensors.HasData);
        Assert.Equal(100, sensors.Score);
        Assert.Equal(0, sensors.Weight);
        Assert.Equal(1, sensors.Unknowns);

        Assert.Equal(100, r.Score);
        Assert.Equal(HealthLevel.Excellent, r.Level);
        Assert.True(r.Axis(HealthAxis.Events)!.HasData);
        Assert.Equal(0, r.Axis(HealthAxis.Events)!.Warnings);
    }

    [Fact]
    public void AllUnknown_YieldsNoData_Score100()
    {
        var r = _svc.Compute(new[]
        {
            Sig(HealthAxis.Smart, HealthSeverity.Unknown),
            Sig(HealthAxis.Stress, HealthSeverity.Unknown),
            Sig(HealthAxis.Sensors, HealthSeverity.Unknown),
            Sig(HealthAxis.Events, HealthSeverity.Unknown)
        });

        Assert.False(r.HasData);
        Assert.Equal(100, r.Score);
        Assert.All(r.Axes, a => Assert.False(a.HasData));
        Assert.Empty(r.Breakdown());
    }

    [Fact]
    public void BatteryAxis_CountsWhenPresent_DevicesAxisOnlyWhenPresent()
    {
        var noBattery = _svc.Compute(AllOk());
        Assert.NotNull(noBattery.Axis(HealthAxis.Battery));
        Assert.False(noBattery.Axis(HealthAxis.Battery)!.HasData);
        Assert.Equal(4, noBattery.Breakdown().Count);

        var signals = AllOk();
        signals.Add(Sig(HealthAxis.Battery, HealthSeverity.Ok));
        var withBattery = _svc.Compute(signals);
        Assert.True(withBattery.Axis(HealthAxis.Battery)!.HasData);
        Assert.Equal(100, withBattery.Score);
        Assert.Equal(5, withBattery.Breakdown().Count);

        signals.Add(Sig(HealthAxis.Devices, HealthSeverity.Warning));
        var withDevices = _svc.Compute(signals);
        Assert.NotNull(withDevices.Axis(HealthAxis.Devices));
        Assert.Equal(85, withDevices.Axis(HealthAxis.Devices)!.Score);
        Assert.True(withDevices.Score < 100);
        Assert.Equal(HealthLevel.Good, withDevices.Level);
    }

    [Fact]
    public void Breakdown_ContainsOnlyAxesWithData_WithStableKeys()
    {
        var signals = AllOk();
        signals.Add(Sig(HealthAxis.Battery, HealthSeverity.Critical));
        var r = _svc.Compute(signals);

        var bd = r.Breakdown();
        Assert.Equal(new[] { "smart", "stress", "sensors", "events", "battery" }, bd.Keys.ToArray());
        Assert.Equal(60, bd["battery"]);
        Assert.Equal(100, bd["smart"]);
        Assert.DoesNotContain("devices", bd.Keys);
    }

    [Fact]
    public void LevelColors_MatchGrades()
    {
        Assert.Equal("#3FB950", HealthScoreService.ColorForLevel(HealthLevel.Excellent));
        Assert.Equal("#8BC34A", HealthScoreService.ColorForLevel(HealthLevel.Good));
        Assert.Equal("#D29922", HealthScoreService.ColorForLevel(HealthLevel.Fair));
        Assert.Equal("#F85149", HealthScoreService.ColorForLevel(HealthLevel.Poor));
        Assert.Equal("Отлично", HealthScoreService.LevelTitle(HealthLevel.Excellent));
        Assert.Equal("Хорошо", HealthScoreService.LevelTitle(HealthLevel.Good));
        Assert.Equal("Есть замечания", HealthScoreService.LevelTitle(HealthLevel.Fair));
        Assert.Equal("Плохо", HealthScoreService.LevelTitle(HealthLevel.Poor));
    }

    [Fact]
    public void FairGrade_WhenManyWarnings_ButNoCritical()
    {
        // Warnings on 4 axes: smart 70 (2), stress 55 (3), sensors 70 (2), events 85 (1);
        // overall = (0.25*70 + 0.25*55 + 0.20*70 + 0.15*85) / 0.85 = 68.2 -> 68, Fair (no critical, no axis below 50).
        var signals = new List<HealthSignal>
        {
            Sig(HealthAxis.Smart, HealthSeverity.Warning),
            Sig(HealthAxis.Smart, HealthSeverity.Warning),
            Sig(HealthAxis.Stress, HealthSeverity.Warning),
            Sig(HealthAxis.Stress, HealthSeverity.Warning),
            Sig(HealthAxis.Stress, HealthSeverity.Warning),
            Sig(HealthAxis.Sensors, HealthSeverity.Warning),
            Sig(HealthAxis.Sensors, HealthSeverity.Warning),
            Sig(HealthAxis.Events, HealthSeverity.Warning)
        };

        var r = _svc.Compute(signals);
        // smart 70, stress 55, sensors 70, events 85 -> (17.5 + 13.75 + 14 + 12.75) / 0.85 = 68.2 -> 68
        Assert.Equal(70, r.Axis(HealthAxis.Smart)!.Score);
        Assert.Equal(55, r.Axis(HealthAxis.Stress)!.Score);
        Assert.Equal(68, r.Score);
        Assert.Equal(HealthLevel.Fair, r.Level);
        Assert.Equal(HealthScoreService.ColorFair, r.Color);
    }

    [Fact]
    public void VerdictService_AllOk_MapsTo100()
    {
        var verdict = new VerdictService().Evaluate(
            new HardwareInfo { CpuName = "Test CPU", CpuCores = 4, CpuThreads = 8, RamTotalGb = 16 },
            new List<SmartInfo>
            {
                new()
                {
                    Model = "Test SSD", MediaType = "NVMe", SizeGb = 500, Health = "OK",
                    PowerOnHours = 1200, Wear = 10, ReadErrors = 0, WriteErrors = 0, TemperatureC = 35
                }
            },
            new EventSummary { TotalErrors = 0, TotalWarnings = 0, TopProviders = new List<string>() },
            stress: null, benchmarks: null, sensors: null);

        var signals = verdict.Select(v => new HealthSignal
        {
            Axis = MapAxis(v.Area),
            Severity = v.Status switch
            {
                VerdictStatus.Warning => HealthSeverity.Warning,
                VerdictStatus.Critical => HealthSeverity.Critical,
                VerdictStatus.Ok => HealthSeverity.Ok,
                _ => HealthSeverity.Unknown
            }
        }).ToList();

        var r = _svc.Compute(signals);
        Assert.Equal(100, r.Score);
        Assert.Equal(HealthLevel.Excellent, r.Level);
        Assert.True(r.Axis(HealthAxis.Smart)!.HasData);
        Assert.False(r.Axis(HealthAxis.Battery)!.HasData);
    }

    private static HealthAxis MapAxis(string area) => area switch
    {
        VerdictService.AreaSmart => HealthAxis.Smart,
        VerdictService.AreaStress => HealthAxis.Stress,
        VerdictService.AreaSensors => HealthAxis.Sensors,
        VerdictService.AreaEvents => HealthAxis.Events,
        VerdictService.AreaBattery => HealthAxis.Battery,
        VerdictService.AreaDevices => HealthAxis.Devices,
        _ => HealthAxis.Sensors
    };
}

public class HealthHistoryTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;

    public HealthHistoryTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "aio-st-health-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "health-history.json");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static HealthHistoryEntry Entry(int score, DateTime ts, string overall = "Ok") => new()
    {
        Timestamp = ts,
        Score = score,
        CpuTemp = 55.5,
        GpuTemp = 61.2,
        DiskWear = 12,
        VerdictOverall = overall,
        Breakdown = new Dictionary<string, int> { ["smart"] = 100, ["sensors"] = score }
    };

    [Fact]
    public void RoundTrip_SaveRead_KeepsAllFields()
    {
        var svc = new HealthHistoryService(_path);
        var t0 = new DateTime(2026, 12, 18, 10, 0, 0);
        Assert.True(svc.Append(Entry(100, t0)));
        Assert.True(svc.Append(Entry(82, t0.AddMinutes(5), "Warning")));

        var loaded = new HealthHistoryService(_path).Load();
        Assert.Equal(2, loaded.Count);

        var first = loaded[0];
        Assert.Equal(t0, first.Timestamp);
        Assert.Equal(100, first.Score);
        Assert.Equal(55.5, first.CpuTemp);
        Assert.Equal(61.2, first.GpuTemp);
        Assert.Equal(12, first.DiskWear);
        Assert.Equal("Ok", first.VerdictOverall);
        Assert.Equal(100, first.Breakdown!["smart"]);
        Assert.Equal(100, first.Breakdown!["sensors"]);

        var second = loaded[1];
        Assert.Equal(82, second.Score);
        Assert.Equal(t0.AddMinutes(5), second.Timestamp);
        Assert.Equal("Warning", second.VerdictOverall);
    }

    [Fact]
    public void Save_CreatesFolder_AndWritesExpectedJsonFields()
    {
        var nested = Path.Combine(_dir, "sub", "health-history.json");
        var svc = new HealthHistoryService(nested);
        Assert.True(svc.Save(new[] { Entry(91, new DateTime(2026, 12, 18, 11, 30, 0), "Warning") }));

        var json = File.ReadAllText(nested, Encoding.UTF8);
        Assert.Contains("\"timestamp\"", json);
        Assert.Contains("\"score\"", json);
        Assert.Contains("\"cpuTemp\"", json);
        Assert.Contains("\"gpuTemp\"", json);
        Assert.Contains("\"diskWear\"", json);
        Assert.Contains("\"verdictOverall\"", json);
        Assert.Contains("\"breakdown\"", json);
        Assert.Contains("\"smart\"", json);
    }

    [Fact]
    public void Missing_Or_Corrupted_File_LoadsEmpty_WithoutThrowing()
    {
        var missing = new HealthHistoryService(Path.Combine(_dir, "nope.json"));
        Assert.Empty(missing.Load());

        var corruptPath = Path.Combine(_dir, "corrupt.json");
        File.WriteAllText(corruptPath, "{ not a json [");
        var corrupt = new HealthHistoryService(corruptPath);
        Assert.Empty(corrupt.Load());

        Assert.False(corrupt.Append(null));
    }

    [Fact]
    public void Append_TrimsToMaxEntries_KeepsNewest()
    {
        var svc = new HealthHistoryService(_path);
        var start = new DateTime(2026, 1, 1, 0, 0, 0);
        for (int i = 0; i < HealthHistoryService.MaxEntries + 5; i++)
            Assert.True(svc.Append(Entry(i % 101, start.AddMinutes(i))));

        var loaded = svc.Load();
        Assert.Equal(HealthHistoryService.MaxEntries, loaded.Count);
        Assert.Equal(200, HealthHistoryService.MaxEntries);
        // Entries 0..4 were dropped, the newest 200 are kept in ascending order.
        Assert.Equal(start.AddMinutes(5), loaded[0].Timestamp);
        Assert.Equal(start.AddMinutes(204), loaded[loaded.Count - 1].Timestamp);
        Assert.Equal(204 % 101, loaded[loaded.Count - 1].Score);
    }

    [Fact]
    public void Save_TrimsAndSorts_ByTimestamp()
    {
        var svc = new HealthHistoryService(_path);
        var start = new DateTime(2026, 1, 1, 0, 0, 0);
        var entries = Enumerable.Range(0, 250)
            .Select(i => Entry(i % 101, start.AddMinutes(249 - i))) // reversed order on purpose
            .ToList();

        Assert.True(svc.Save(entries));
        var loaded = svc.Load();
        Assert.Equal(HealthHistoryService.MaxEntries, loaded.Count);
        Assert.True(loaded.Zip(loaded.Skip(1), (a, b) => a.Timestamp <= b.Timestamp).All(x => x));
        // Reversed: timestamps are start+249..start+0, after sorting the newest 200 are start+50..start+249
        Assert.Equal(start.AddMinutes(50), loaded[0].Timestamp);
        Assert.Equal(start.AddMinutes(249), loaded[loaded.Count - 1].Timestamp);
    }

    [Fact]
    public void FromScore_BuildsEntry_FromResult()
    {
        var score = new HealthScoreService().Compute(new[]
        {
            new HealthSignal { Axis = HealthAxis.Sensors, Severity = HealthSeverity.Warning },
            new HealthSignal { Axis = HealthAxis.Events, Severity = HealthSeverity.Ok }
        });
        var ts = new DateTime(2026, 12, 18, 12, 0, 0);

        var entry = HealthHistoryService.FromScore(score, "Warning", cpuTemp: 64.44, gpuTemp: double.NaN, diskWear: 7, timestamp: ts);

        Assert.Equal(ts, entry.Timestamp);
        Assert.Equal(score.Score, entry.Score);
        Assert.Equal("Warning", entry.VerdictOverall);
        Assert.Equal(64.4, entry.CpuTemp);
        Assert.Null(entry.GpuTemp);
        Assert.Equal(7, entry.DiskWear);
        Assert.Equal(score.Breakdown()["sensors"], entry.Breakdown!["sensors"]);
        Assert.Equal(score.Breakdown()["events"], entry.Breakdown!["events"]);
        Assert.False(entry.Breakdown.ContainsKey("smart"));
    }

    [Fact]
    public void NullMetrics_RoundTripAsNull_AndClearEmpties()
    {
        var svc = new HealthHistoryService(_path);
        Assert.True(svc.Append(new HealthHistoryEntry
        {
            Timestamp = DateTime.Now,
            Score = 100,
            VerdictOverall = "Unknown"
        }));

        var loaded = svc.Load();
        Assert.Single(loaded);
        Assert.Null(loaded[0].CpuTemp);
        Assert.Null(loaded[0].GpuTemp);
        Assert.Null(loaded[0].DiskWear);
        Assert.Null(loaded[0].Breakdown);

        Assert.True(svc.Clear());
        Assert.Empty(svc.Load());
    }
}
