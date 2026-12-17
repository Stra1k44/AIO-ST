namespace AIO.St.Stress.Models;

public enum StressKind { Cpu, CpuRam, Memory, Gpu, Disk, Power, Network, Vram, Integer, Cache, Linpack, GpuVariable, GpuAdaptive, DiskRead, DiskWrite, GpuCompute, All }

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
