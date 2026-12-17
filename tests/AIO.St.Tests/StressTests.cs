using System;
using System.Collections.Generic;
using System.Threading;
using AIO.St.Stress;
using AIO.St.Stress.Engines;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class StressTests
{
    [Fact]
    public void CpuStressEngine_Run_One_Second_Produces_Clean_Result()
    {
        var engine = new CpuStressEngine();
        Assert.Equal(StressKind.Cpu, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.Cpu,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0, // без лимита: тест не зависит от датчиков температуры
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.True(result.Duration > TimeSpan.Zero, "Duration должен быть больше нуля");
        Assert.Equal(0, result.Errors);
        Assert.True(result.AvgCpuLoadPct >= 0, "AvgCpuLoadPct должен быть >= 0");
        Assert.NotNull(result.Samples);
        Assert.True(result.Samples.Count >= 1, "Должен быть хотя бы один сэмпл");
    }

    [Fact]
    public async System.Threading.Tasks.Task StressTestRunner_RunAsync_Cpu_Two_Seconds_Returns_Cpu_Result()
    {
        var runner = new StressTestRunner(null!);
        var config = new StressConfig
        {
            Kind = StressKind.Cpu,
            Duration = TimeSpan.FromSeconds(2),
            MaxTemperatureC = 0,
        };

        var result = await runner.RunAsync(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.Cpu, result.Kind);
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.True(result.Errors >= 0);
        Assert.True(result.Samples != null && result.Samples.Count >= 1);
    }

    [Fact]
    public void StressTestRunner_SupportedKinds_Contains_Cpu_And_Others()
    {
        var kinds = StressTestRunner.SupportedKinds;

        Assert.NotNull(kinds);
        Assert.Contains(StressKind.Cpu, kinds);
        Assert.Contains(StressKind.Memory, kinds);
        Assert.Contains(StressKind.Disk, kinds);
        Assert.Contains(StressKind.Network, kinds);
        Assert.Contains(StressKind.Integer, kinds);
        Assert.Contains(StressKind.Cache, kinds);
        Assert.Contains(StressKind.Linpack, kinds);
        Assert.Contains(StressKind.GpuVariable, kinds);
        Assert.Contains(StressKind.GpuAdaptive, kinds);
        Assert.Contains(StressKind.DiskRead, kinds);
        Assert.Contains(StressKind.DiskWrite, kinds);
        Assert.Contains(StressKind.GpuCompute, kinds);
    }

    [Fact]
    public void CpuIntegerStressEngine_Run_One_Second_Produces_Clean_Result()
    {
        var engine = new CpuIntegerStressEngine();
        Assert.Equal(StressKind.Integer, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.Integer,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.Integer, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count >= 1, "Должен быть хотя бы один сэмпл");
    }

    [Fact]
    public void CpuCacheStressEngine_Run_One_Second_Produces_Clean_Result()
    {
        var engine = new CpuCacheStressEngine();
        Assert.Equal(StressKind.Cache, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.Cache,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.Cache, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count >= 1, "Должен быть хотя бы один сэмпл");
    }

    [Fact]
    public void CpuLinpackStressEngine_Run_One_Second_Produces_Clean_Result()
    {
        var engine = new CpuLinpackStressEngine();
        Assert.Equal(StressKind.Linpack, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.Linpack,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.Linpack, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count >= 1, "Должен быть хотя бы один сэмпл");
    }

    [Fact]
    public void GpuStressEngine_Run_One_Second_Does_Not_Throw()
    {
        var engine = new GpuStressEngine();
        Assert.Equal(StressKind.Gpu, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.Gpu,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.Gpu, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count >= 0);
        Assert.True(result.Samples.Count > 0 || !string.IsNullOrWhiteSpace(result.Summary),
            "GPU тест: либо есть сэмплы, либо graceful Summary");
    }

    [Fact]
    public void GpuStressEngine_Variable_Run_One_Second_Produces_Clean_Result()
    {
        var engine = new GpuStressEngine(GpuStressMode.Variable);
        Assert.Equal(StressKind.GpuVariable, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.GpuVariable,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.GpuVariable, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count > 0 || !string.IsNullOrWhiteSpace(result.Summary),
            "GPU Variable: либо есть сэмплы, либо graceful Summary");
    }

    [Fact]
    public void GpuStressEngine_Adaptive_Run_Two_Seconds_Produces_Clean_Result()
    {
        var engine = new GpuStressEngine(GpuStressMode.Adaptive);
        Assert.Equal(StressKind.GpuAdaptive, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.GpuAdaptive,
            Duration = TimeSpan.FromSeconds(2),
            MaxTemperatureC = 0,
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.GpuAdaptive, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count > 0 || !string.IsNullOrWhiteSpace(result.Summary),
            "GPU Adaptive: либо есть сэмплы, либо graceful Summary");
    }

    [Fact]
    public void GpuComputeStressEngine_Run_One_Second_Does_Not_Throw()
    {
        var engine = new GpuComputeStressEngine();
        Assert.Equal(StressKind.GpuCompute, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.GpuCompute,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
        };

        StressResult? result = null;
        var ex = Record.Exception(() => result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None));

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal(StressKind.GpuCompute, result!.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count >= 1 || !string.IsNullOrWhiteSpace(result.Summary),
            "GPU Compute: либо есть сэмплы, либо graceful Summary");
    }

    [Fact]
    public void StressKindParser_Kinds_All_And_GpuCompute_Are_Parsed()
    {
        Assert.True(StressKindParser.TryParse("gpucompute", out var gpuCompute));
        Assert.Equal(StressKind.GpuCompute, gpuCompute);

        Assert.True(StressKindParser.TryParse("all", out var all));
        Assert.Equal(StressKind.All, all);

        Assert.True(StressKindParser.TryParse(" ALL ", out var allUpper));
        Assert.Equal(StressKind.All, allUpper);

        Assert.False(StressKindParser.TryParse("bogus", out _));
    }

    [Fact]
    public void DiskStressEngine_Read_Run_One_Second_Produces_Clean_Result()
    {
        var engine = new DiskStressEngine(DiskStressMode.Read);
        Assert.Equal(StressKind.DiskRead, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.DiskRead,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.DiskRead, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count >= 1, "Должен быть хотя бы один сэмпл");
        Assert.True(result.ThroughputAvg >= 0, "ThroughputAvg должен быть >= 0");
    }

    [Fact]
    public void DiskStressEngine_Write_Run_One_Second_Produces_Clean_Result()
    {
        var engine = new DiskStressEngine(DiskStressMode.Write);
        Assert.Equal(StressKind.DiskWrite, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.DiskWrite,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.DiskWrite, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count >= 1, "Должен быть хотя бы один сэмпл");
        Assert.True(result.ThroughputAvg >= 0, "ThroughputAvg должен быть >= 0");
    }

    [Fact]
    public void BenchmarkRunner_RunGpu_Does_Not_Throw_And_Returns_Name()
    {
        var runner = new BenchmarkRunner();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = runner.RunGpu());
        sw.Stop();

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(result!.Name), "Name не должен быть пустым");
        Assert.Equal("fps", result.Unit);
        Assert.True(result.Score >= 0, "Score должен быть >= 0");
        Assert.False(string.IsNullOrWhiteSpace(result.Details), "Details не должен быть пустым");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30),
            $"RunGpu должен укладываться в 30 с, фактически {sw.Elapsed.TotalSeconds:0.0} с");
    }

    [Fact]
    public void VramStressEngine_Run_One_Second_Does_Not_Throw()
    {
        var engine = new VramStressEngine();
        Assert.Equal(StressKind.Vram, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.Vram,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
        };

        var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.Vram, result.Kind);
        Assert.True(result.Errors >= 0);
        Assert.True(result.Samples.Count > 0 || !string.IsNullOrWhiteSpace(result.Summary),
            "VRAM тест: либо есть сэмплы, либо graceful Summary");
    }

    [Fact]
    public void StressConfig_Has_Contract_Defaults()
    {
        var config = new StressConfig();

        Assert.Equal(StressKind.Cpu, config.Kind);
        Assert.Equal(TimeSpan.Zero, config.Duration);
        Assert.Equal(0, config.Threads);
        Assert.Equal(90, config.MaxTemperatureC);
        Assert.Equal(CpuInstructionSet.Auto, config.InstructionSet);
        Assert.Equal(50, config.MemoryPercent);
        Assert.Equal(string.Empty, config.DiskPath);
        Assert.Equal("8.8.8.8", config.NetworkHost);
    }
}
