using System;
using System.Collections.Generic;
using System.Linq;
using AIO.St.Core.Models;
using AIO.St.Stress;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class VerdictTests
{
    private readonly VerdictService _svc = new();

    private static HardwareInfo Hw() => new()
    {
        CpuName = "Test CPU",
        CpuCores = 4,
        CpuThreads = 8,
        RamTotalGb = 16
    };

    private static SmartInfo GoodDisk() => new()
    {
        Model = "Test SSD",
        MediaType = "NVMe",
        SizeGb = 500,
        Health = "OK",
        PowerOnHours = 1200,
        Wear = 10,
        ReadErrors = 0,
        WriteErrors = 0,
        TemperatureC = 35
    };

    private static EventSummary CleanEvents() => new()
    {
        TotalErrors = 1,
        TotalWarnings = 2,
        TopProviders = new List<string> { "Kernel-General: 1" }
    };

    private List<VerdictItem> Eval(
        List<SmartInfo>? smart = null,
        EventSummary? events = null,
        IReadOnlyList<StressResult>? stress = null,
        IReadOnlyList<BenchmarkResult>? bench = null,
        IReadOnlyList<SensorItem>? sensors = null)
        => _svc.Evaluate(Hw(), smart ?? new List<SmartInfo> { GoodDisk() }, events ?? CleanEvents(), stress, bench, sensors);

    private static SensorItem Sensor(SensorKind kind, string name, double value, string hw = "Motherboard") => new()
    {
        Hardware = hw,
        Kind = kind,
        Name = name,
        Value = value
    };

    [Fact]
    public void Smart_BadHealth_IsCritical()
    {
        var disk = GoodDisk();
        disk.Health = "Unhealthy";
        var items = Eval(smart: new List<SmartInfo> { disk });

        var item = Assert.Single(items.Where(i => i.Area == VerdictService.AreaSmart));
        Assert.Equal(VerdictStatus.Critical, item.Status);
    }

    [Fact]
    public void Smart_WearErrorsAndTemperature_AreWarnings()
    {
        var wear = GoodDisk();
        wear.Wear = 80;
        Assert.Equal(VerdictStatus.Warning, Eval(smart: new List<SmartInfo> { wear }).First(i => i.Area == VerdictService.AreaSmart).Status);

        var errors = GoodDisk();
        errors.ReadErrors = 2;
        errors.WriteErrors = 1;
        Assert.Equal(VerdictStatus.Warning, Eval(smart: new List<SmartInfo> { errors }).First(i => i.Area == VerdictService.AreaSmart).Status);

        var hot = GoodDisk();
        hot.TemperatureC = 60;
        Assert.Equal(VerdictStatus.Warning, Eval(smart: new List<SmartInfo> { hot }).First(i => i.Area == VerdictService.AreaSmart).Status);
    }

    [Fact]
    public void Smart_ZeroCounters_IsUnknown_WithAdminHint()
    {
        var disk = GoodDisk();
        disk.PowerOnHours = 0;
        disk.Wear = 0;
        disk.TemperatureC = 0;
        var item = Eval(smart: new List<SmartInfo> { disk }).First(i => i.Area == VerdictService.AreaSmart);

        Assert.Equal(VerdictStatus.Unknown, item.Status);
        Assert.Contains("администратора", item.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Stress_ErrorsAndTemperatureStop_AreCritical()
    {
        var withErrors = new StressResult { Kind = StressKind.Cpu, Errors = 3, AvgCpuClockMhz = 0 };
        var run1 = Eval(stress: new[] { withErrors });
        Assert.Equal(VerdictStatus.Critical, run1.First(i => i.Area == VerdictService.AreaStress).Status);

        var tempStop = new StressResult { Kind = StressKind.Cpu, Errors = 0, StoppedByTemperature = true };
        var run2 = Eval(stress: new[] { tempStop });
        Assert.Equal(VerdictStatus.Critical, run2.First(i => i.Area == VerdictService.AreaStress).Status);
    }

    [Fact]
    public void Stress_Throttling_IsWarning_AndHealthyRun_IsOk()
    {
        var throttled = new StressResult
        {
            Kind = StressKind.Cpu,
            Errors = 0,
            AvgCpuClockMhz = 2800,
            Samples = new List<StressSample>
            {
                new() { CpuClockMhz = 4400 },
                new() { CpuClockMhz = 4000 },
                new() { CpuClockMhz = 4200 }
            }
        };
        var bad = Eval(stress: new[] { throttled });
        Assert.Equal(VerdictStatus.Warning, bad.First(i => i.Area == VerdictService.AreaStress).Status);

        var healthy = new StressResult
        {
            Kind = StressKind.Cpu,
            Errors = 0,
            AvgCpuClockMhz = 4100,
            Samples = new List<StressSample> { new() { CpuClockMhz = 4200 } }
        };
        var good = Eval(stress: new[] { healthy });
        Assert.Equal(VerdictStatus.Ok, good.First(i => i.Area == VerdictService.AreaStress).Status);
    }

    [Fact]
    public void Sensors_Voltages_AreChecked()
    {
        var warn12 = Eval(sensors: new[] { Sensor(SensorKind.Voltage, "+12V", 11.2) });
        Assert.Contains(warn12, i => i.Area == VerdictService.AreaSensors && i.Status == VerdictStatus.Warning);

        var crit12 = Eval(sensors: new[] { Sensor(SensorKind.Voltage, "+12V", 10.5) });
        Assert.Contains(crit12, i => i.Area == VerdictService.AreaSensors && i.Status == VerdictStatus.Critical);

        var warn5 = Eval(sensors: new[] { Sensor(SensorKind.Voltage, "+5V", 4.5) });
        Assert.Contains(warn5, i => i.Area == VerdictService.AreaSensors && i.Status == VerdictStatus.Warning);

        var warn33 = Eval(sensors: new[] { Sensor(SensorKind.Voltage, "+3.3V", 3.0) });
        Assert.Contains(warn33, i => i.Area == VerdictService.AreaSensors && i.Status == VerdictStatus.Warning);

        var normal = Eval(sensors: new[]
        {
            Sensor(SensorKind.Voltage, "+12V", 12.0),
            Sensor(SensorKind.Voltage, "+5V", 5.0),
            Sensor(SensorKind.Voltage, "+3.3V", 3.3)
        });
        Assert.All(normal.Where(i => i.Area == VerdictService.AreaSensors), i => Assert.Equal(VerdictStatus.Ok, i.Status));
    }

    [Fact]
    public void Sensors_GpuTemperature_And_StoppedFan_AreWarnings()
    {
        var gpuHot = Eval(sensors: new[]
        {
            Sensor(SensorKind.Temperature, "GPU Core", 86, "GPU")
        });
        Assert.Contains(gpuHot, i => i.Area == VerdictService.AreaSensors && i.Status == VerdictStatus.Warning);

        var fanDead = Eval(sensors: new[]
        {
            Sensor(SensorKind.Fan, "CPU Fan", 0, "Motherboard"),
            Sensor(SensorKind.Temperature, "CPU Package", 75, "CPU")
        });
        Assert.Contains(fanDead, i => i.Area == VerdictService.AreaSensors && i.Status == VerdictStatus.Warning);

        var fanIdle = Eval(sensors: new[]
        {
            Sensor(SensorKind.Fan, "CPU Fan", 0, "Motherboard"),
            Sensor(SensorKind.Temperature, "CPU Package", 45, "CPU")
        });
        Assert.All(fanIdle.Where(i => i.Area == VerdictService.AreaSensors), i => Assert.Equal(VerdictStatus.Ok, i.Status));
    }

    [Fact]
    public void Events_Whea_IsWarning_OtherwiseOk()
    {
        var whea = new EventSummary
        {
            TotalErrors = 2,
            TopProviders = new List<string> { "WHEA-Logger: 2" }
        };
        var bad = Eval(events: whea).First(i => i.Area == VerdictService.AreaEvents);
        Assert.Equal(VerdictStatus.Warning, bad.Status);

        var ok = Eval(events: CleanEvents()).First(i => i.Area == VerdictService.AreaEvents);
        Assert.Equal(VerdictStatus.Ok, ok.Status);
    }

    [Fact]
    public void EmptyData_YieldsUnknown_NoData()
    {
        var items = _svc.Evaluate(new HardwareInfo(), new List<SmartInfo>(), null!, null, null, null);

        Assert.Equal(4, items.Count);
        Assert.All(items, i => Assert.Equal(VerdictStatus.Unknown, i.Status));
        Assert.All(items, i => Assert.Contains("нет данных", i.Detail, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Aggregate_UsesCriticalOverWarningOverOk()
    {
        Assert.Equal(VerdictStatus.Unknown, VerdictService.Aggregate(Array.Empty<VerdictItem>()));

        var okOnly = new[] { new VerdictItem { Status = VerdictStatus.Ok }, new VerdictItem { Status = VerdictStatus.Unknown } };
        Assert.Equal(VerdictStatus.Ok, VerdictService.Aggregate(okOnly));

        var warn = new[] { new VerdictItem { Status = VerdictStatus.Ok }, new VerdictItem { Status = VerdictStatus.Warning } };
        Assert.Equal(VerdictStatus.Warning, VerdictService.Aggregate(warn));

        var crit = new[] { new VerdictItem { Status = VerdictStatus.Warning }, new VerdictItem { Status = VerdictStatus.Critical } };
        Assert.Equal(VerdictStatus.Critical, VerdictService.Aggregate(crit));
    }
}
