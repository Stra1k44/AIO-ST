using AIO.St.Stress.Support;

namespace AIO.St.Stress.Models;

public enum StressKind { Cpu, CpuRam, Memory, Gpu, Disk, Power, Network, Vram, Integer, Cache, Linpack, GpuVariable, GpuAdaptive, DiskRead, DiskWrite, GpuCompute, DiskRandom, DiskMix, All, GpuD3D11 }

/// <summary>Режим стресс-теста (аналог OCCT): Normal — обычная нагрузка, Extreme — усиленная.</summary>
public enum StressMode { Normal, Extreme }

/// <summary>Тип нагрузки (аналог OCCT): Steady — ровная, Variable — циклическая (волна/пауза).</summary>
public enum StressLoadType { Steady, Variable }

/// <summary>Единый разбор текстовых имён режима стресса (CLI/тесты): normal | extreme.</summary>
public static class StressModeParser
{
    public static bool TryParse(string? text, out StressMode mode)
    {
        switch ((text ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "normal":
            case "standard":
                mode = StressMode.Normal;
                return true;
            case "extreme":
                mode = StressMode.Extreme;
                return true;
            default:
                mode = StressMode.Normal;
                return false;
        }
    }
}

/// <summary>Единый разбор текстовых имён типа нагрузки (CLI/тесты): steady | variable.</summary>
public static class StressLoadTypeParser
{
    public static bool TryParse(string? text, out StressLoadType loadType)
    {
        switch ((text ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "steady":
            case "stable":
                loadType = StressLoadType.Steady;
                return true;
            case "variable":
            case "var":
                loadType = StressLoadType.Variable;
                return true;
            default:
                loadType = StressLoadType.Steady;
                return false;
        }
    }
}

/// <summary>Единый разбор текстовых имён видов стресса (CLI/отчёт/тесты).</summary>
public static class StressKindParser
{
    public static bool TryParse(string? text, out StressKind kind)
    {
        switch ((text ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "cpu": kind = StressKind.Cpu; return true;
            case "cpurem":
            case "cpuram": kind = StressKind.CpuRam; return true;
            case "memory":
            case "mem": kind = StressKind.Memory; return true;
            case "gpu": kind = StressKind.Gpu; return true;
            case "gpucompute": kind = StressKind.GpuCompute; return true;
            case "gpud3d11": kind = StressKind.GpuD3D11; return true;
            case "vram": kind = StressKind.Vram; return true;
            case "disk": kind = StressKind.Disk; return true;
            case "power": kind = StressKind.Power; return true;
            case "network":
            case "net": kind = StressKind.Network; return true;
            case "integer": kind = StressKind.Integer; return true;
            case "cache": kind = StressKind.Cache; return true;
            case "linpack": kind = StressKind.Linpack; return true;
            case "gpuvariable": kind = StressKind.GpuVariable; return true;
            case "gpuadaptive": kind = StressKind.GpuAdaptive; return true;
            case "diskread": kind = StressKind.DiskRead; return true;
            case "diskwrite": kind = StressKind.DiskWrite; return true;
            case "diskrandom": kind = StressKind.DiskRandom; return true;
            case "diskmix": kind = StressKind.DiskMix; return true;
            case "all": kind = StressKind.All; return true;
            default: kind = StressKind.Cpu; return false;
        }
    }
}

public enum CpuInstructionSet { Auto, Sse2, Avx, Avx2, Fma }

public sealed class StressConfig
{
    public StressKind Kind = StressKind.Cpu;
    public TimeSpan Duration;
    public int Threads = 0;                       // 0 = по числу логических ядер
    public double MaxTemperatureC = 90;           // 0 = без лимита
    public CpuInstructionSet InstructionSet = CpuInstructionSet.Auto;
    public double MemoryPercent = 50;             // для Memory/CpuRam
    public string DiskPath = "";                  // пусто = диск системного каталога
    public string NetworkHost = "8.8.8.8";
    public bool StopOnFirstError = false;         // остановить тест при первой ошибке движка
    public double MaxGpuTemperatureC = 0;         // 0 = не задано -> для GPU-тестов берётся MaxTemperatureC
    public StressMode Mode = StressMode.Normal;         // Normal = обычная нагрузка, Extreme = усиленная
    public StressLoadType LoadType = StressLoadType.Steady; // Steady = ровная, Variable = цикл 4с (3с 100% / 1с ~15%)

    // Общий модулятор нагрузки Variable-режима: создаёт StressTestRunner перед стартом движка
    // (движки при прямом вызове без раннера создают его сами через StressLoadModulator.Ensure).
    internal StressLoadModulator? LoadModulator;
}

public sealed class StressSample
{
    public double Seconds;
    public double CpuLoadPct, CpuTempC, CpuClockMhz, CpuPowerW;
    public double GpuLoadPct, GpuTempC, RamUsedPct, ThroughputMbps;
}

public sealed class StressResult
{
    public StressKind Kind;
    public TimeSpan Duration;
    public int Errors;
    public double MinTempC, MaxTempC, AvgTempC;
    public double AvgCpuLoadPct, AvgCpuClockMhz;
    public double ThroughputAvg;
    public string ThroughputUnit = "";            // "MB/s" | "Mbps" | ""
    public List<StressSample> Samples = new();
    public bool StoppedByTemperature;
    public bool StoppedByError;
    public StressMode Mode = StressMode.Normal;
    public StressLoadType LoadType = StressLoadType.Steady;
    public string Summary = "";
}

/// <summary>Необязательный интерфейс движка: позволяет раннеру видеть ошибки во время выполнения
/// (для StressConfig.StopOnFirstError).</summary>
public interface IStressErrorCounter
{
    int ErrorCount { get; }
}

public sealed class BenchmarkResult
{
    public string Name { get; set; } = "";
    public double Score { get; set; }
    public string Unit { get; set; } = "";
    public string Details { get; set; } = "";}
