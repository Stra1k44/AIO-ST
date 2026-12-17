namespace AIO.St.Stress.Models;

public enum StressKind { Cpu, CpuRam, Memory, Gpu, Disk, Power, Network, Vram, Integer, Cache, Linpack, GpuVariable, GpuAdaptive, DiskRead, DiskWrite }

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
