using AIO.St.Core.Models;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class SensorClassifierTests
{
    private static SensorItem Item(string hardware, string name, string hardwareType = "",
        SensorKind kind = SensorKind.Temperature, double value = 50) => new()
    {
        Hardware = hardware,
        HardwareType = hardwareType,
        Name = name,
        Kind = kind,
        Value = value,
        Unit = kind == SensorKind.Temperature ? "°C" : ""
    };

    [Theory]
    [InlineData("AMD Ryzen 3 3200U with Radeon Vega Mobile Gfx")]
    [InlineData("AMD Ryzen 7 7840U w/ Radeon 780M Graphics")]
    [InlineData("AMD Athlon Silver 3050U with Radeon Graphics")]
    [InlineData("AMD Ryzen 5 5600X 6-Core Processor")]
    [InlineData("Intel(R) Core(TM) i5-13400")]
    public void Cpu_Names_Without_HardwareType_Are_Cpu_Not_Gpu(string hardware)
    {
        var s = Item(hardware, "Tctl/Tdie");

        Assert.True(SensorClassifier.IsCpu(s));
        Assert.False(SensorClassifier.IsGpu(s));
        Assert.False(SensorClassifier.IsMemory(s));
    }

    [Theory]
    [InlineData("AMD Radeon(TM) Vega 3 Graphics")]
    [InlineData("NVIDIA GeForce RTX 3060")]
    [InlineData("Intel(R) UHD Graphics 620")]
    public void Gpu_Names_Without_HardwareType_Are_Gpu_Not_Cpu(string hardware)
    {
        var s = Item(hardware, "GPU Core");

        Assert.True(SensorClassifier.IsGpu(s));
        Assert.False(SensorClassifier.IsCpu(s));
        Assert.False(SensorClassifier.IsMemory(s));
    }

    [Fact]
    public void HardwareType_Cpu_Wins_Over_Radeon_Graphics_In_Apu_Name()
    {
        var s = Item("AMD Ryzen 3 3200U with Radeon Vega Mobile Gfx", "Tctl/Tdie", "Cpu");

        Assert.True(SensorClassifier.IsCpu(s));
        Assert.False(SensorClassifier.IsGpu(s));
    }

    [Fact]
    public void HardwareType_Gpu_Types_Are_Gpu()
    {
        Assert.True(SensorClassifier.IsGpu(Item("AMD Radeon(TM) Vega 3 Graphics", "GPU Core", "Gpu")));
        Assert.True(SensorClassifier.IsGpu(Item("NVIDIA GeForce RTX 3060", "GPU Core", "GpuNvidia")));
        Assert.True(SensorClassifier.IsGpu(Item("AMD Radeon RX 580", "GPU Core", "GpuAmd")));
        Assert.True(SensorClassifier.IsGpu(Item("Intel(R) UHD Graphics 620", "GPU Core", "GpuIntel")));
        Assert.False(SensorClassifier.IsCpu(Item("AMD Radeon(TM) Vega 3 Graphics", "GPU Core", "Gpu")));
    }

    [Fact]
    public void HardwareType_Memory_Is_Memory()
    {
        var s = Item("Generic Memory", "Memory", "Memory", SensorKind.Load, 37);

        Assert.True(SensorClassifier.IsMemory(s));
        Assert.False(SensorClassifier.IsCpu(s));
        Assert.False(SensorClassifier.IsGpu(s));
    }

    [Fact]
    public void HardwareType_NonCpu_Overrides_Name_Heuristic()
    {
        var board = Item("Intel Core CPU Board", "Temperature #1", "Mainboard");
        var superIo = Item("Intel CPU Fan Controller", "CPU Temperature", "SuperIO");

        Assert.False(SensorClassifier.IsCpu(board));
        Assert.False(SensorClassifier.IsGpu(board));
        Assert.False(SensorClassifier.IsCpu(superIo));
        Assert.False(SensorClassifier.IsGpu(superIo));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("")]
    public void Gfx_Sensor_On_Apu_Is_Excluded_From_Cpu_And_Gpu(string hardwareType)
    {
        var s = Item("AMD Ryzen 3 3200U with Radeon Vega Mobile Gfx", "GFX", hardwareType);

        Assert.False(SensorClassifier.IsCpu(s));
        Assert.False(SensorClassifier.IsGpu(s));
    }

    [Fact]
    public void Gfx_Name_On_Gpu_Hardware_Still_Is_Gpu()
    {
        var s = Item("AMD Radeon(TM) Vega 3 Graphics", "GFX", "Gpu");

        Assert.True(SensorClassifier.IsGpu(s));
        Assert.False(SensorClassifier.IsCpu(s));
    }

    [Fact]
    public void Memory_Names_Without_HardwareType_Are_Memory()
    {
        Assert.True(SensorClassifier.IsMemory(Item("Generic Memory", "Memory", kind: SensorKind.Load)));
        Assert.True(SensorClassifier.IsMemory(Item("DDR4 RAM", "Memory", kind: SensorKind.Load)));
    }

    [Fact]
    public void Null_Sensor_Is_Never_Classified()
    {
        Assert.False(SensorClassifier.IsCpu(null));
        Assert.False(SensorClassifier.IsGpu(null));
        Assert.False(SensorClassifier.IsMemory(null));
    }
}
