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
