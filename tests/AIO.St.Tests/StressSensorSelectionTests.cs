using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

/// <summary>
/// Регрессия: LHM отдаёт «CPU Core #N Distance to TjMax» с типом Temperature,
/// но это запас до TjMax (больше = холоднее). Раннер не должен брать его как температуру CPU:
/// иначе в покое показывается 55–61 °C (distance), а под нагрузкой 54–56 °C (реальные ядра) —
/// и кажется, что температура под стрессом не растёт.
/// </summary>
public class StressSensorSelectionTests
{
    private sealed class FakeSensors : ISensorService
    {
        private readonly List<SensorItem> _items;
        public FakeSensors(params SensorItem[] items) => _items = new List<SensorItem>(items);
        public void Open() { }
        public void Update() { }
        public IReadOnlyList<SensorItem> GetAll() => _items;
        public SensorSnapshot GetSnapshot() => new() { Time = DateTime.Now, Sensors = _items };
        public IReadOnlyList<SensorSnapshot> GetHistory() => Array.Empty<SensorSnapshot>();
        public long UpdateCount => 1;
        public void Dispose() { }
    }

    private static SensorItem Temp(string hw, string name, double value) => new()
    {
        Hardware = hw,
        Kind = SensorKind.Temperature,
        Name = name,
        Value = value,
        Unit = "°C",
        Min = value,
        Max = value
    };

    private static SensorItem Sensor(string hw, string hardwareType, string name, SensorKind kind,
        double value, string unit) => new()
    {
        Hardware = hw,
        HardwareType = hardwareType,
        Name = name,
        Kind = kind,
        Value = value,
        Unit = unit,
        Min = value,
        Max = value
    };

    private static async Task<StressResult> RunOneSecondCpu(ISensorService sensors)
    {
        var runner = new StressTestRunner(sensors);
        var cfg = new StressConfig { Kind = StressKind.Cpu, Duration = TimeSpan.FromSeconds(1), MaxTemperatureC = 0 };
        return await runner.RunAsync(cfg, new Progress<StressSample>(), CancellationToken.None);
    }

    [Fact]
    public async Task CpuTemp_Ignores_DistanceToTjMax_Prefers_Package_Or_CoreMax()
    {
        var sensors = new FakeSensors(
            Temp("Intel Core i7-14700F", "Core Max", 55),
            Temp("Intel Core i7-14700F", "CPU Package", 54),
            Temp("Intel Core i7-14700F", "CPU Core #1", 52),
            Temp("Intel Core i7-14700F", "CPU Core #1 Distance to TjMax", 61),
            Temp("NVIDIA GeForce RTX 5060", "GPU Core", 70));

        var result = await RunOneSecondCpu(sensors);

        Assert.True(result.Samples.Count >= 1);
        foreach (var s in result.Samples)
        {
            Assert.InRange(s.CpuTempC, 54, 55);
            Assert.Equal(70, s.GpuTempC);
        }
        Assert.InRange(result.MaxTempC, 54, 55);
    }

    [Fact]
    public async Task CpuTemp_FallsBack_To_CoreTemps_When_No_PackageSensor()
    {
        var sensors = new FakeSensors(
            Temp("Intel Core i7-14700F", "CPU Core #1", 48),
            Temp("Intel Core i7-14700F", "Core Average", 45),
            Temp("Intel Core i7-14700F", "CPU Core #1 Distance to TjMax", 60));

        var result = await RunOneSecondCpu(sensors);

        Assert.True(result.Samples.Count >= 1);
        Assert.InRange(result.Samples[0].CpuTempC, 47, 48);
    }

    [Fact]
    public async Task CpuTemp_Is_Zero_When_Only_DistanceToTjMax_Exists()
    {
        var sensors = new FakeSensors(
            Temp("Intel Core i7-14700F", "CPU Core #1 Distance to TjMax", 60));

        var result = await RunOneSecondCpu(sensors);

        Assert.True(result.Samples.Count >= 1);
        Assert.Equal(0, result.Samples[0].CpuTempC);
    }

    [Fact]
    public async Task Apu_Ryzen3200U_Reads_CpuSensors_And_Falls_Back_To_D3D_For_GpuLoad()
    {
        const string cpuHw = "AMD Ryzen 3 3200U with Radeon Vega Mobile Gfx";
        const string gpuHw = "AMD Radeon(TM) Vega 3 Graphics";

        var sensors = new FakeSensors(
            Sensor(cpuHw, "Cpu", "Tctl/Tdie", SensorKind.Temperature, 59, "°C"),
            Sensor(cpuHw, "Cpu", "CPU Core #1", SensorKind.Temperature, 50, "°C"),
            Sensor(cpuHw, "Cpu", "CPU Core #2", SensorKind.Temperature, 51, "°C"),
            Sensor(cpuHw, "Cpu", "CPU Core #3", SensorKind.Temperature, 52, "°C"),
            Sensor(cpuHw, "Cpu", "CPU Core #4", SensorKind.Temperature, 53, "°C"),
            Sensor(cpuHw, "Cpu", "CPU Package", SensorKind.Power, 15, "W"),
            Sensor(cpuHw, "Cpu", "CPU Core #1", SensorKind.Clock, 2945, "MHz"),
            Sensor(cpuHw, "Cpu", "CPU Total", SensorKind.Load, 99, "%"),
            Sensor(cpuHw, "Cpu", "GFX", SensorKind.Temperature, 47, "°C"),
            Sensor(gpuHw, "Gpu", "GPU Core", SensorKind.Load, 0, "%"),
            Sensor(gpuHw, "Gpu", "D3D 3D", SensorKind.Load, 11, "%"));

        var result = await RunOneSecondCpu(sensors);

        Assert.True(result.Samples.Count >= 1);
        foreach (var s in result.Samples)
        {
            Assert.Equal(59, s.CpuTempC, 3);
            Assert.Equal(2945, s.CpuClockMhz, 3);
            Assert.Equal(15, s.CpuPowerW, 3);
            Assert.Equal(0, s.GpuTempC, 3);
            Assert.Equal(11, s.GpuLoadPct, 3);
        }
        Assert.Equal(59, result.MaxTempC, 3);
    }

    [Fact]
    public async Task Apu_Ignores_GFX_And_Reads_CpuTemp_Without_HardwareType()
    {
        // Fallback heuristic path: no HardwareType, APU hardware name has both Ryzen and Radeon.
        var sensors = new FakeSensors(
            Temp("AMD Ryzen 5 5600X 6-Core Processor", "Tctl/Tdie", 61),
            Temp("AMD Ryzen 5 5600X 6-Core Processor", "GFX", 45),
            Temp("AMD Radeon(TM) Vega 3 Graphics", "GPU Core", 40));

        var result = await RunOneSecondCpu(sensors);

        Assert.True(result.Samples.Count >= 1);
        foreach (var s in result.Samples)
        {
            Assert.Equal(61, s.CpuTempC, 3);
            Assert.Equal(40, s.GpuTempC, 3);
        }
    }
}
