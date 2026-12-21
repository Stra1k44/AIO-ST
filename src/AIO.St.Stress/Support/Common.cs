using System.Runtime.InteropServices;
using System.Management;
using AIO.St.Stress.Models;

#pragma warning disable CA1416 // WMI is Windows-only by design

namespace AIO.St.Stress.Support;

internal sealed class ActionProgress<T> : IProgress<T>
{
    private readonly Action<T> _action;
    public ActionProgress(Action<T> action) => _action = action;
    public void Report(T value)
    {
        try { _action(value); } catch { }
    }
}

internal static class ProgressUtil
{
    public static void Report(IProgress<StressSample>? progress, StressSample sample)
    {
        try { progress?.Report(sample); } catch { }
    }
}

internal readonly struct MemorySnapshot
{
    public readonly ulong TotalPhys;
    public readonly ulong AvailPhys;
    public readonly double UsedPct;

    public MemorySnapshot(ulong total, ulong avail, double used)
    {
        TotalPhys = total;
        AvailPhys = avail;
        UsedPct = used;
    }
}

internal static class MemoryStatus
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    public static MemorySnapshot Get()
    {
        try
        {
            var st = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref st))
                return new MemorySnapshot(st.ullTotalPhys, st.ullAvailPhys, Math.Clamp(st.dwMemoryLoad, 0, 100));
        }
        catch { }
        return new MemorySnapshot(0, 0, 0);
    }

    public static double UsedPct() => Get().UsedPct;
}

/// <summary>
/// Optional ACPI thermal zone temperature (Kelvin*10 -> Celsius) via WMI.
/// Returns 0 when unavailable (no admin rights, no thermal zone, WMI error).
/// </summary>
internal static class ThermalMonitor
{
    private static readonly object _lock = new();
    private static DateTime _lastAttempt = DateTime.MinValue;
    private static bool _available = true;

    public static double ReadTempC()
    {
        lock (_lock)
        {
            if (!_available && (DateTime.UtcNow - _lastAttempt).TotalSeconds < 60) return 0;
            _lastAttempt = DateTime.UtcNow;
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    @"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
                double max = 0;
                using var col = searcher.Get();
                foreach (ManagementObject mo in col)
                {
                    try
                    {
                        object? val = mo["CurrentTemperature"];
                        if (val != null)
                        {
                            double raw = Convert.ToDouble(val);
                            double c = raw / 10.0 - 273.15;
                            if (c > max && c < 200) max = c;
                        }
                    }
                    catch { }
                    finally
                    {
                        try { mo.Dispose(); } catch { }
                    }
                }
                _available = true;
                return max;
            }
            catch
            {
                _available = false;
                return 0;
            }
        }
    }
}

public static class ResultBuilder
{
    public static string KindLabel(StressKind kind) => kind switch
    {
        StressKind.Cpu => "CPU",
        StressKind.CpuRam => "CPU+RAM",
        StressKind.Memory => "RAM",
        StressKind.Gpu => "GPU",
        StressKind.Disk => "Disk",
        StressKind.Power => "Power",
        StressKind.Network => "Network",
        StressKind.Vram => "VRAM",
        StressKind.Integer => "CPU Integer",
        StressKind.Cache => "CPU Cache",
        StressKind.Linpack => "Linpack",
        StressKind.GpuVariable => "GPU Variable",
        StressKind.GpuAdaptive => "GPU Adaptive",
        StressKind.DiskRead => "Disk Read",
        StressKind.DiskWrite => "Disk Write",
        StressKind.DiskRandom => "Диск: random 4K",
        StressKind.DiskMix => "Диск: random 4K mix",
        StressKind.GpuCompute => "GPU Compute",
        StressKind.GpuD3D11 => "GPU Compute (D3D11)",
        StressKind.All => "All",
        _ => kind.ToString()
    };

    public static double TempFor(StressKind kind, StressSample s)
    {
        // Не подменять отсутствующую температуру CPU температурой GPU (и наоборот):
        // без прав администратора CPU-датчиков нет, и «42 °C» для CPU-теста было бы враньём
        // (для ИИ-отчёта это особенно критично). Power — максимум из обоих.
        return kind switch
        {
            StressKind.Gpu or StressKind.Vram or StressKind.GpuVariable or StressKind.GpuAdaptive
                or StressKind.GpuCompute or StressKind.GpuD3D11 => s.GpuTempC,
            StressKind.Power => Math.Max(s.CpuTempC, s.GpuTempC),
            StressKind.DiskRandom or StressKind.DiskMix => 0,
            _ => s.CpuTempC
        };
    }

    public static StressResult Build(
        StressKind kind, TimeSpan duration, int errors, List<StressSample> samples,
        bool stoppedByTemp, double throughputAvg, string throughputUnit, string? summaryOverride = null,
        bool stoppedByError = false, StressMode mode = StressMode.Normal,
        StressLoadType loadType = StressLoadType.Steady,
        StressThreadMode threadMode = StressThreadMode.Auto, int effectiveThreads = 0,
        StressDataSet dataSet = StressDataSet.Large, string coreCycling = "")
    {
        samples ??= new List<StressSample>();
        double minT = double.MaxValue, maxT = double.MinValue, sumT = 0; int nT = 0;
        double sumLoad = 0, sumClock = 0; int nSamples = 0, nClock = 0;

        foreach (var s in samples)
        {
            if (s == null) continue;
            nSamples++;
            double t = TempFor(kind, s);
            // 255 °C — sentinel LHM «нет данных»; не пускаем в агрегаты
            if (t > 0 && t < 150)
            {
                if (t < minT) minT = t;
                if (t > maxT) maxT = t;
                sumT += t;
                nT++;
            }
            sumLoad += s.CpuLoadPct;
            if (s.CpuClockMhz > 0) { sumClock += s.CpuClockMhz; nClock++; }
        }

        // Детектор троттлинга: один проход по сэмплам, отсутствие Clock/Temp безопасно.
        var throttling = new ThrottlingDetector();
        throttling.ObserveRange(samples);

        var r = new StressResult
        {
            Kind = kind,
            Duration = duration,
            Errors = errors,
            StoppedByTemperature = stoppedByTemp,
            StoppedByError = stoppedByError,
            MinTempC = nT > 0 ? minT : 0,
            MaxTempC = nT > 0 ? maxT : 0,
            AvgTempC = nT > 0 ? sumT / nT : 0,
            AvgCpuLoadPct = nSamples > 0 ? sumLoad / nSamples : 0,
            AvgCpuClockMhz = nClock > 0 ? sumClock / nClock : 0,
            ThroughputAvg = throughputAvg,
            ThroughputUnit = throughputUnit ?? "",
            Samples = samples,
            Mode = mode,
            LoadType = loadType,
            ThreadMode = threadMode,
            DataSet = dataSet,
            CoreCycling = coreCycling ?? "",
            ThrottlingDetected = throttling.Detected,
            ThrottlingEvents = throttling.Count,
            ThrottlingSummary = throttling.Detected ? throttling.BuildSummary() : ""
        };
        string summary = summaryOverride ?? BuildSummary(kind, r, effectiveThreads);
        if (r.ThrottlingDetected && !summary.Contains("throttling:", StringComparison.OrdinalIgnoreCase))
            summary += $", throttling: {r.ThrottlingEvents} event(s)";
        r.Summary = summary;
        return r;
    }

    public static string BuildSummary(StressKind kind, StressResult r, int effectiveThreads = 0)
    {
        var parts = new List<string>(8);
        if (kind is StressKind.Cpu or StressKind.CpuRam or StressKind.Power or StressKind.Integer or StressKind.Cache or StressKind.Linpack)
            parts.Add($"{r.AvgCpuLoadPct:0}% load");
        if (r.AvgTempC > 0) parts.Add($"{r.AvgTempC:0.0}\u00B0C avg");
        if (!string.IsNullOrEmpty(r.ThroughputUnit) && r.ThroughputAvg > 0)
            parts.Add($"{r.ThroughputAvg:0.0} {r.ThroughputUnit}");
        parts.Add($"{r.Errors} errors");
        if (r.StoppedByTemperature) parts.Add("stopped by temperature");
        if (r.StoppedByError) parts.Add("stopped by errors");
        string modeNote = ModeNote(kind, r.Mode, r.LoadType);
        if (modeNote.Length > 0) parts.Add(modeNote);
        string threadNote = ThreadNote(r.ThreadMode, effectiveThreads, r.CoreCycling);
        if (threadNote.Length > 0) parts.Add(threadNote);
        string dataNote = StressDataSetInfo.Note(r.DataSet);
        if (dataNote.Length > 0) parts.Add(dataNote);
        if (r.ThrottlingDetected) parts.Add($"throttling: {r.ThrottlingEvents} event(s)");
        return $"{KindLabel(kind)}: {string.Join(", ", parts)}";
    }

    /// <summary>
    /// Пометка ThreadMode для Summary: Fixed — «fixed threads (N)», CoreCycling — список ядер.
    /// Пустая строка для Auto (текущее поведение).
    /// </summary>
    public static string ThreadNote(StressThreadMode threadMode, int effectiveThreads, string? coreCycling = null)
    {
        if (threadMode == StressThreadMode.Fixed)
        {
            int n = effectiveThreads > 0 ? effectiveThreads : 0;
            return n > 0 ? $"fixed threads ({n})" : "fixed threads";
        }
        if (threadMode == StressThreadMode.CoreCycling)
        {
            string cores = (coreCycling ?? "").Trim();
            return cores.Length > 0 ? $"core cycling: core {cores}" : "core cycling (1 thread)";
        }
        return "";
    }

    /// <summary>
    /// Краткое описание отличий Extreme/Variable для Summary: чем именно отличается нагрузка.
    /// Пустая строка для Normal+Steady (текущее поведение, Summary не меняется).
    /// </summary>
    public static string ModeNote(StressKind kind, StressMode mode, StressLoadType loadType)
    {
        var notes = new List<string>(2);

        if (mode == StressMode.Extreme)
        {
            string detail = kind switch
            {
                StressKind.Cpu or StressKind.CpuRam or StressKind.Integer or StressKind.Cache
                    => "2x chunk iterations, Highest thread priority",
                StressKind.Linpack => "Highest thread priority, rare stop checks",
                StressKind.Memory => "2x memory ops per batch",
                StressKind.Power => "CPU 2x chunk + Highest priority, 2 disk streams",
                StressKind.Disk or StressKind.DiskRead or StressKind.DiskWrite
                    => "2 IO streams, 16 MB buffers",
                StressKind.DiskRandom or StressKind.DiskMix => "up to 8 worker threads",
                StressKind.Gpu or StressKind.GpuVariable or StressKind.GpuAdaptive
                    => "2x draw passes per frame",
                StressKind.GpuCompute => "2x compute inner iterations",
                StressKind.GpuD3D11 => "2x D3D11 inner iterations",
                _ => "extra load not applicable for this kind"
            };
            notes.Add($"extreme mode ({detail})");
        }

        if (loadType == StressLoadType.Variable)
            notes.Add($"variable load (4s cycle: 3s 100% / 1s {StressLoadModulator.RestLoadPct:0}%)");

        return string.Join(", ", notes);
    }
}
