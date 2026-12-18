using System;
using System.Collections.Generic;
using System.Threading;
using AIO.St.Stress;
using AIO.St.Stress.Engines;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;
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
        Assert.Contains(StressKind.DiskRandom, kinds);
        Assert.Contains(StressKind.DiskMix, kinds);
    }

    [Fact]
    public void DiskRandomStressEngine_Run_Two_Seconds_Produces_Clean_Result()
    {
        var engine = new DiskRandomStressEngine();
        Assert.Equal(StressKind.DiskRandom, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.DiskRandom,
            Duration = TimeSpan.FromSeconds(2),
            MaxTemperatureC = 0,
            Threads = 2,
        };

        StressResult? result = null;
        var ex = Record.Exception(() => result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None));

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal(StressKind.DiskRandom, result!.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count >= 1, "Должен быть хотя бы один сэмпл");
        Assert.Equal("IOPS", result.ThroughputUnit);
        Assert.True(result.ThroughputAvg >= 0, "ThroughputAvg (IOPS) должен быть >= 0");
    }

    [Fact]
    public void StressKindParser_DiskRandom_And_DiskMix_Are_Parsed()
    {
        Assert.True(StressKindParser.TryParse("diskrandom", out var rnd));
        Assert.Equal(StressKind.DiskRandom, rnd);

        Assert.True(StressKindParser.TryParse("diskmix", out var mix));
        Assert.Equal(StressKind.DiskMix, mix);
    }

    [Fact]
    public async System.Threading.Tasks.Task StressTestRunner_RunAsync_DiskRandom_Two_Seconds_Returns_Clean_Result()
    {
        var runner = new StressTestRunner(null!);
        var config = new StressConfig
        {
            Kind = StressKind.DiskRandom,
            Duration = TimeSpan.FromSeconds(2),
            MaxTemperatureC = 0,
            Threads = 2,
        };

        var result = await runner.RunAsync(config, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.DiskRandom, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples != null && result.Samples.Count >= 1);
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
        Assert.Equal(StressMode.Normal, config.Mode);
        Assert.Equal(StressLoadType.Steady, config.LoadType);
    }

    [Fact]
    public void StressModeParser_Parses_Normal_And_Extreme()
    {
        Assert.True(StressModeParser.TryParse("normal", out var normal));
        Assert.Equal(StressMode.Normal, normal);

        Assert.True(StressModeParser.TryParse(" EXTREME ", out var extreme));
        Assert.Equal(StressMode.Extreme, extreme);

        Assert.False(StressModeParser.TryParse("bogus", out var fallback));
        Assert.Equal(StressMode.Normal, fallback);
        Assert.False(StressModeParser.TryParse(null, out _));
    }

    [Fact]
    public void StressLoadTypeParser_Parses_Steady_And_Variable()
    {
        Assert.True(StressLoadTypeParser.TryParse("steady", out var steady));
        Assert.Equal(StressLoadType.Steady, steady);

        Assert.True(StressLoadTypeParser.TryParse(" Variable ", out var variable));
        Assert.Equal(StressLoadType.Variable, variable);

        Assert.False(StressLoadTypeParser.TryParse("bogus", out var fallback));
        Assert.Equal(StressLoadType.Steady, fallback);
        Assert.False(StressLoadTypeParser.TryParse(null, out _));
    }

    [Fact]
    public void StressLoadModulator_Waveform_Has_Full_And_Rest_Phases()
    {
        // Цикл 4 с: 3 с полная нагрузка (с плавным спадом к 3.0 с) → 1 с пауза 15%.
        Assert.Equal(100.0, StressLoadModulator.LoadPctAt(0.0), 3);
        Assert.Equal(100.0, StressLoadModulator.LoadPctAt(2.0), 3);
        Assert.Equal(15.0, StressLoadModulator.LoadPctAt(3.0), 3);
        Assert.Equal(15.0, StressLoadModulator.LoadPctAt(3.5), 3);
        Assert.Equal(100.0, StressLoadModulator.LoadPctAt(4.0), 3);
        Assert.Equal(100.0, StressLoadModulator.LoadPctAt(5.0), 3);

        // Спад/подъём плавные (середина перехода ~57.5%).
        double midDown = StressLoadModulator.LoadPctAt(3.0 - StressLoadModulator.RampSeconds / 2);
        Assert.InRange(midDown, 40.0, 75.0);

        // Средняя за цикл заметно ниже 100%.
        double sum = 0;
        for (int i = 0; i < 400; i++) sum += StressLoadModulator.LoadPctAt(i * 0.01);
        double avg = sum / 400;
        Assert.True(avg < 85.0, $"Средняя нагрузка за цикл должна быть заметно ниже 100%, получено {avg:0.0}%");
        Assert.True(avg > 50.0, $"Средняя нагрузка за цикл должна быть > 50%, получено {avg:0.0}%");
    }

    [Fact]
    public async System.Threading.Tasks.Task StressTestRunner_Variable_Load_Cpu_Five_Seconds_Is_Clean_And_Lower_Than_Steady()
    {
        var runner = new StressTestRunner(null!);

        var steady = await runner.RunAsync(new StressConfig
        {
            Kind = StressKind.Cpu,
            Duration = TimeSpan.FromSeconds(2),
            MaxTemperatureC = 0,
        }, new Progress<StressSample>(), CancellationToken.None);

        var variable = await runner.RunAsync(new StressConfig
        {
            Kind = StressKind.Cpu,
            Duration = TimeSpan.FromSeconds(5),
            MaxTemperatureC = 0,
            LoadType = StressLoadType.Variable,
        }, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(variable);
        Assert.Equal(StressKind.Cpu, variable.Kind);
        Assert.Equal(0, variable.Errors);
        Assert.Equal(StressLoadType.Variable, variable.LoadType);
        Assert.Contains("variable", variable.Summary, StringComparison.OrdinalIgnoreCase);

        // Средняя загрузка в Variable заметно ниже, чем в Steady (цикл 3 с 100% + 1 с ~15%).
        Assert.True(variable.AvgCpuLoadPct < steady.AvgCpuLoadPct - 5.0,
            $"Variable avg load {variable.AvgCpuLoadPct:0.0}% должна быть ниже Steady {steady.AvgCpuLoadPct:0.0}%");
        Assert.True(variable.AvgCpuLoadPct < 95.0,
            $"Variable avg load должна быть заметно ниже 100%, получено {variable.AvgCpuLoadPct:0.0}%");

        // Нагрузка колеблется (есть и полная фаза, и пауза).
        Assert.True(variable.Samples.Count >= 5, "Должно быть достаточно сэмплов для 5-секундного прогона");
        double maxLoad = 0, minLoad = 100;
        foreach (var s in variable.Samples)
        {
            if (s.CpuLoadPct > maxLoad) maxLoad = s.CpuLoadPct;
            if (s.CpuLoadPct < minLoad) minLoad = s.CpuLoadPct;
        }
        Assert.True(maxLoad - minLoad > 30.0,
            $"Нагрузка должна колебаться: min {minLoad:0.0}%, max {maxLoad:0.0}%");
    }

    [Fact]
    public async System.Threading.Tasks.Task StressTestRunner_Extreme_Mode_Cpu_Is_Clean_And_Noted_In_Summary()
    {
        var runner = new StressTestRunner(null!);
        var result = await runner.RunAsync(new StressConfig
        {
            Kind = StressKind.Cpu,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
            Mode = StressMode.Extreme,
        }, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(StressKind.Cpu, result.Kind);
        Assert.Equal(0, result.Errors);
        Assert.Equal(StressMode.Extreme, result.Mode);
        Assert.Contains("extreme", result.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.True(result.Samples != null && result.Samples.Count >= 1);
    }

    [Fact]
    public void DiskStressEngine_Write_Variable_Load_Pauses_In_Rest_Phase()
    {
        var engine = new DiskStressEngine(DiskStressMode.Write);
        var config = new StressConfig
        {
            Kind = StressKind.DiskWrite,
            Duration = TimeSpan.FromSeconds(3.5),
            MaxTemperatureC = 0,
            LoadType = StressLoadType.Variable,
        };

        StressResult? result = null;
        var ex = Record.Exception(() => result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None));

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal(StressKind.DiskWrite, result!.Kind);
        Assert.Equal(0, result.Errors);
        Assert.Equal(StressLoadType.Variable, result.LoadType);
        Assert.Contains("variable", result.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.True(result.Samples.Count >= 5, "Должен быть хотя бы один сэмпл на 200 мс окно");

        // В фазе паузы (1 с из 4 с) новых операций нет -> есть сэмплы с почти нулевой пропускной способностью.
        double min = double.MaxValue;
        foreach (var s in result.Samples) if (s.ThroughputMbps < min) min = s.ThroughputMbps;
        Assert.True(min < 5.0, $"Ожидалась пауза с ~0 MB/s в Variable-режиме, минимум {min:0.0} MB/s (avg {result.ThroughputAvg:0.0})");
    }

    [Fact]
    public void StressConfig_Thread_And_DataSet_Defaults_And_ResolveThreads()
    {
        var config = new StressConfig();
        Assert.Equal(StressThreadMode.Auto, config.ThreadMode);
        Assert.Equal(0, config.FixedThreads);
        Assert.Equal(0, config.StartCycle);
        Assert.Equal(60, config.CycleSeconds);
        Assert.Equal(StressDataSet.Large, config.DataSet);

        // Auto + Threads=0 -> по числу логических ядер.
        Assert.Equal(Math.Clamp(Environment.ProcessorCount, 1, 256), config.ResolveThreads());

        // Fixed: явное число потоков, 0 = авто (Threads / ProcessorCount).
        config.ThreadMode = StressThreadMode.Fixed;
        config.FixedThreads = 2;
        Assert.Equal(2, config.ResolveThreads());

        config.FixedThreads = 0;
        config.Threads = 3;
        Assert.Equal(3, config.ResolveThreads());
        config.Threads = 0;
        Assert.Equal(Math.Clamp(Environment.ProcessorCount, 1, 256), config.ResolveThreads());

        // CoreCycling: всегда один поток.
        config.ThreadMode = StressThreadMode.CoreCycling;
        Assert.Equal(1, config.ResolveThreads());
    }

    [Fact]
    public void StressThreadModeParser_Parses_Auto_Fixed_And_Cycle()
    {
        Assert.True(StressThreadModeParser.TryParse("auto", out var auto));
        Assert.Equal(StressThreadMode.Auto, auto);

        Assert.True(StressThreadModeParser.TryParse(" FIXED ", out var fixedMode));
        Assert.Equal(StressThreadMode.Fixed, fixedMode);

        Assert.True(StressThreadModeParser.TryParse("cycle", out var cycle));
        Assert.Equal(StressThreadMode.CoreCycling, cycle);

        Assert.True(StressThreadModeParser.TryParse("corecycling", out var coreCycling));
        Assert.Equal(StressThreadMode.CoreCycling, coreCycling);

        Assert.False(StressThreadModeParser.TryParse("bogus", out var fallback));
        Assert.Equal(StressThreadMode.Auto, fallback);
        Assert.False(StressThreadModeParser.TryParse(null, out _));
    }

    [Fact]
    public void StressDataSetParser_Parses_Small_Medium_Large()
    {
        Assert.True(StressDataSetParser.TryParse("small", out var small));
        Assert.Equal(StressDataSet.Small, small);

        Assert.True(StressDataSetParser.TryParse(" Medium ", out var medium));
        Assert.Equal(StressDataSet.Medium, medium);

        Assert.True(StressDataSetParser.TryParse("large", out var large));
        Assert.Equal(StressDataSet.Large, large);

        Assert.False(StressDataSetParser.TryParse("bogus", out var fallback));
        Assert.Equal(StressDataSet.Large, fallback);
        Assert.False(StressDataSetParser.TryParse(null, out _));
    }

    [Fact]
    public void CpuStressEngine_CoreCycling_Six_Seconds_Switches_Cores()
    {
        var engine = new CpuStressEngine();
        var config = new StressConfig
        {
            Kind = StressKind.Cpu,
            Duration = TimeSpan.FromSeconds(6),
            MaxTemperatureC = 0,
            ThreadMode = StressThreadMode.CoreCycling,
            StartCycle = 0,
            CycleSeconds = 2,
        };

        StressResult? result = null;
        var ex = Record.Exception(() => result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None));

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal(0, result!.Errors);
        Assert.True(result.Samples.Count >= 1, "Должен быть хотя бы один сэмпл");
        Assert.Equal(StressThreadMode.CoreCycling, result.ThreadMode);
        Assert.Contains("core cycling", result.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(result.CoreCycling), "CoreCycling должен содержать список ядер");

        // Смена ядра: сэмплы несут CoreIndex, за 6 с при 2 с на ядро должно смениться минимум 2 ядра (если ядер >= 2).
        var cores = new HashSet<int>();
        foreach (var s in result.Samples)
        {
            Assert.True(s.CoreIndex >= 0, "CoreIndex должен быть заполнен в CoreCycling");
            cores.Add(s.CoreIndex);
        }
        int expectedDistinct = Math.Min(2, Math.Max(1, Environment.ProcessorCount));
        Assert.True(cores.Count >= expectedDistinct,
            $"Ожидалось минимум {expectedDistinct} ядра, посещено: {string.Join(",", cores)}");
    }

    [Fact]
    public void CpuStressEngine_DataSet_Small_And_Large_Are_Clean()
    {
        var engine = new CpuStressEngine();

        var small = engine.Run(new StressConfig
        {
            Kind = StressKind.Cpu,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
            DataSet = StressDataSet.Small,
        }, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(small);
        Assert.Equal(0, small.Errors);
        Assert.Equal(StressDataSet.Small, small.DataSet);
        Assert.Contains("dataset small", small.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.True(small.Samples.Count >= 1);

        var large = engine.Run(new StressConfig
        {
            Kind = StressKind.Cpu,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
            DataSet = StressDataSet.Large,
        }, new Progress<StressSample>(), CancellationToken.None);

        Assert.NotNull(large);
        Assert.Equal(0, large.Errors);
        Assert.Equal(StressDataSet.Large, large.DataSet);
        Assert.DoesNotContain("dataset", large.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.True(large.Samples.Count >= 1);
    }

    [Fact]
    public void CpuStressEngine_FixedThreads_Two_Is_Clean()
    {
        var engine = new CpuStressEngine();
        var config = new StressConfig
        {
            Kind = StressKind.Cpu,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
            ThreadMode = StressThreadMode.Fixed,
            FixedThreads = 2,
        };

        StressResult? result = null;
        var ex = Record.Exception(() => result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None));

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal(0, result!.Errors);
        Assert.Equal(StressThreadMode.Fixed, result.ThreadMode);
        Assert.Contains("fixed threads (2)", result.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.True(result.Samples.Count >= 1);
    }

    [Fact]
    public void Integer_Cache_Memory_DataSet_Small_Are_Clean()
    {
        var integer = new CpuIntegerStressEngine().Run(new StressConfig
        {
            Kind = StressKind.Integer,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
            DataSet = StressDataSet.Small,
        }, new Progress<StressSample>(), CancellationToken.None);
        Assert.NotNull(integer);
        Assert.Equal(0, integer.Errors);
        Assert.Contains("dataset small", integer.Summary, StringComparison.OrdinalIgnoreCase);

        var cache = new CpuCacheStressEngine().Run(new StressConfig
        {
            Kind = StressKind.Cache,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
            DataSet = StressDataSet.Small,
        }, new Progress<StressSample>(), CancellationToken.None);
        Assert.NotNull(cache);
        Assert.Equal(0, cache.Errors);
        Assert.Contains("dataset small", cache.Summary, StringComparison.OrdinalIgnoreCase);

        var memory = new MemoryStressEngine().Run(new StressConfig
        {
            Kind = StressKind.Memory,
            Duration = TimeSpan.FromSeconds(1),
            MaxTemperatureC = 0,
            DataSet = StressDataSet.Small,
        }, new Progress<StressSample>(), CancellationToken.None);
        Assert.NotNull(memory);
        Assert.Equal(0, memory.Errors);
        Assert.Contains("dataset small", memory.Summary, StringComparison.OrdinalIgnoreCase);
    }
}
