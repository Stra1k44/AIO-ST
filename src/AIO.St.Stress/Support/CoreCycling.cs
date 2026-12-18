using System.Runtime.InteropServices;
using AIO.St.Stress.Models;

namespace AIO.St.Stress.Support;

/// <summary>
/// Привязка потока к логическому ядру (как Core Cycling в OCCT) через SetThreadAffinityMask.
/// </summary>
internal static class CoreCycler
{
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr SetThreadAffinityMask(IntPtr hThread, UIntPtr dwThreadAffinityMask);

    public static int CoreCount => Math.Max(1, Environment.ProcessorCount);

    public static int NormalizeStart(int start)
    {
        int n = CoreCount;
        return ((start % n) + n) % n;
    }

    /// <summary>Ядро после <paramref name="steps"/> переключений, начиная со <paramref name="start"/> (по кругу).</summary>
    public static int CoreAfter(int start, int steps)
    {
        int n = CoreCount;
        long s = ((long)start % n + n) % n;
        return (int)((s + steps) % n);
    }

    /// <summary>Привязать текущий поток к одному логическому ядру. false — не удалось (например, ядро >= 64).</summary>
    public static bool PinToCore(int core)
    {
        try
        {
            if (core < 0 || core >= 64) return false;
            var mask = new UIntPtr(1UL << core);
            return SetThreadAffinityMask(GetCurrentThread(), mask) != UIntPtr.Zero;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>Общее состояние Core Cycling для раннера/CLI: текущее ядро и список посещённых.</summary>
internal sealed class CoreCycleTracker
{
    private int _current = -1;
    private readonly List<int> _visited = new();
    private readonly object _lock = new();

    public int Current => Volatile.Read(ref _current);

    public void Report(int core)
    {
        Volatile.Write(ref _current, core);
        lock (_lock)
        {
            if (_visited.Count == 0 || _visited[^1] != core) _visited.Add(core);
        }
    }

    public int[] Visited()
    {
        lock (_lock) return _visited.ToArray();
    }
}

/// <summary>Рабочий набор Data Set (Small — L1, Medium — L2/L3, Large — текущее поведение/RAM).</summary>
internal static class StressDataSetInfo
{
    public const int SmallBytes = 32 * 1024;        // ~16–64 КБ, L1
    public const int MediumBytes = 2 * 1024 * 1024; // ~1–4 МБ, L2/L3

    /// <summary>Размер дополнительного буфера рабочего набора для CPU/Integer (0 = без буфера, текущее поведение).</summary>
    public static int WorkingSetBytes(StressDataSet dataSet) => dataSet switch
    {
        StressDataSet.Small => SmallBytes,
        StressDataSet.Medium => MediumBytes,
        _ => 0
    };

    public static string Note(StressDataSet dataSet) => dataSet switch
    {
        StressDataSet.Small => "dataset small (L1 ~32 KB working set)",
        StressDataSet.Medium => "dataset medium (L2/L3 ~2 MB working set)",
        _ => ""
    };

    /// <summary>Детерминированный проход по буферу (одна запись/чтение на 64-байтную линию) с контрольной суммой.</summary>
    public static double Touch(byte[] buffer, int seed)
    {
        byte b = unchecked((byte)(seed * 131 + 17));
        for (int i = 0; i < buffer.Length; i += 64)
            buffer[i] = unchecked((byte)(b + (byte)(i >> 6)));
        double sum = 0;
        for (int i = 0; i < buffer.Length; i += 64)
            sum += buffer[i];
        return sum;
    }
}
