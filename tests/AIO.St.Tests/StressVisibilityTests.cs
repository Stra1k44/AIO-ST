using System;
using System.Collections.Generic;
using System.Linq;
using AIO.St.App.ViewModels;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class StressVisibilityTests
{
    // One entry per StressKind value with the expected (ShowCpuOptions, ShowGpuOptions, ShowThreadOptions).
    public static IEnumerable<object[]> ExpectedVisibility => new[]
    {
        new object[] { StressKind.Cpu,          true,  false, true  },
        new object[] { StressKind.CpuRam,       true,  false, true  },
        new object[] { StressKind.Memory,       false, false, false },
        new object[] { StressKind.Gpu,          false, true,  false },
        new object[] { StressKind.Disk,         false, false, false },
        new object[] { StressKind.Power,        false, false, false },
        new object[] { StressKind.Network,      false, false, false },
        new object[] { StressKind.Vram,         false, true,  false },
        new object[] { StressKind.Integer,      true,  false, true  },
        new object[] { StressKind.Cache,        true,  false, true  },
        new object[] { StressKind.Linpack,      true,  false, true  },
        new object[] { StressKind.GpuVariable,  false, true,  false },
        new object[] { StressKind.GpuAdaptive,  false, true,  false },
        new object[] { StressKind.DiskRead,     false, false, false },
        new object[] { StressKind.DiskWrite,    false, false, false },
        new object[] { StressKind.GpuCompute,   false, true,  false },
        new object[] { StressKind.DiskRandom,   false, false, false },
        new object[] { StressKind.DiskMix,      false, false, false },
        new object[] { StressKind.All,          true,  true,  true  },
        new object[] { StressKind.GpuD3D11,     false, true,  false },
    };

    [Theory]
    [MemberData(nameof(ExpectedVisibility))]
    public void Classifier_Returns_Expected_Visibility_For_Kind(
        StressKind kind, bool expectCpu, bool expectGpu, bool expectThread)
    {
        Assert.Equal(expectCpu, StressViewOptions.ShowCpuOptions(kind));
        Assert.Equal(expectGpu, StressViewOptions.ShowGpuOptions(kind));
        Assert.Equal(expectThread, StressViewOptions.ShowThreadOptions(kind));
    }

    [Fact]
    public void ExpectedVisibility_Covers_Every_StressKind_Value()
    {
        var expected = ExpectedVisibility.Select(r => (StressKind)r[0]).ToList();
        var all = Enum.GetValues<StressKind>();
        Assert.Equal(all.Length, expected.Count);
        Assert.Equal(all.OrderBy(k => k), expected.OrderBy(k => k));
    }

    [Fact]
    public void All_Shows_Every_Option()
    {
        Assert.True(StressViewOptions.ShowCpuOptions(StressKind.All));
        Assert.True(StressViewOptions.ShowGpuOptions(StressKind.All));
        Assert.True(StressViewOptions.ShowThreadOptions(StressKind.All));
    }

    [Theory]
    [InlineData(StressKind.Memory)]
    [InlineData(StressKind.Disk)]
    [InlineData(StressKind.DiskRead)]
    [InlineData(StressKind.DiskWrite)]
    [InlineData(StressKind.DiskRandom)]
    [InlineData(StressKind.DiskMix)]
    [InlineData(StressKind.Power)]
    [InlineData(StressKind.Network)]
    public void Memory_Disk_Power_Network_Hide_Everything(StressKind kind)
    {
        Assert.False(StressViewOptions.ShowCpuOptions(kind));
        Assert.False(StressViewOptions.ShowGpuOptions(kind));
        Assert.False(StressViewOptions.ShowThreadOptions(kind));
    }

    [Theory]
    [InlineData(StressKind.Gpu)]
    [InlineData(StressKind.Vram)]
    [InlineData(StressKind.GpuVariable)]
    [InlineData(StressKind.GpuAdaptive)]
    [InlineData(StressKind.GpuCompute)]
    [InlineData(StressKind.GpuD3D11)]
    public void Gpu_Family_Shows_Only_Gpu_Options(StressKind kind)
    {
        Assert.False(StressViewOptions.ShowCpuOptions(kind));
        Assert.True(StressViewOptions.ShowGpuOptions(kind));
        Assert.False(StressViewOptions.ShowThreadOptions(kind));
    }

    [Theory]
    [InlineData(StressKind.Cpu)]
    [InlineData(StressKind.CpuRam)]
    [InlineData(StressKind.Integer)]
    [InlineData(StressKind.Cache)]
    [InlineData(StressKind.Linpack)]
    public void Cpu_Family_Shows_Cpu_And_Thread_Options_Only(StressKind kind)
    {
        Assert.True(StressViewOptions.ShowCpuOptions(kind));
        Assert.False(StressViewOptions.ShowGpuOptions(kind));
        Assert.True(StressViewOptions.ShowThreadOptions(kind));
    }
}
