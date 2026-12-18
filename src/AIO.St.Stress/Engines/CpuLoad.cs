using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

/// <summary>
/// Background CPU burner. Runs N worker threads doing SIMD math and verifying
/// every chunk against a reference result (mismatch / NaN / Infinity -> error).
/// </summary>
internal sealed class CpuLoad : IDisposable
{
    private const int ChunkIterations = 100_000;
    // Extreme: чанк в 2 раза длиннее -> меньше сверок/точек синхронизации на ту же работу.
    private const int ExtremeChunkIterations = 200_000;

    // Windows 11 Power Throttling: a background/console process without a visible window gets
    // EcoQoS and is scheduled onto the E-cores only (on i7-14700F: ~12 of 28 threads -> ~45% load).
    // Opt out for the process so the CPU burn actually reaches 100% on every logical core.
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr hProcess, int infoClass, ref PowerThrottlingState info, int size);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }

    static CpuLoad()
    {
        try
        {
            var state = new PowerThrottlingState { Version = 1, ControlMask = 1 /* EXECUTION_SPEED */, StateMask = 0 /* off */ };
            SetProcessInformation(System.Diagnostics.Process.GetCurrentProcess().Handle, 4 /* ProcessPowerThrottling */, ref state,
                System.Runtime.InteropServices.Marshal.SizeOf<PowerThrottlingState>());
        }
        catch { }
    }

    private readonly Thread[] _threads;
    private readonly CpuInstructionSet _isa;
    private readonly StressLoadModulator? _modulator;
    private readonly int _chunkIterations;
    private volatile bool _stop;
    private int _errors;

    public CpuInstructionSet EffectiveInstructionSet => _isa;
    public int Errors => Volatile.Read(ref _errors);

    public CpuLoad(int threads, CpuInstructionSet requested, StressLoadModulator? modulator = null, bool extreme = false)
    {
        _isa = Resolve(requested);
        _modulator = modulator;
        _chunkIterations = extreme ? ExtremeChunkIterations : ChunkIterations;
        int count = threads <= 0 ? Environment.ProcessorCount : threads;
        count = Math.Clamp(count, 1, 256);
        _threads = new Thread[count];
        for (int i = 0; i < count; i++)
        {
            int index = i;
            var t = new Thread(() => Worker(index))
            {
                IsBackground = true,
                Name = $"AIO-ST CPU stress {index}"
            };
            if (extreme)
            {
                // Extreme: потоки без резерва — максимальный приоритет планировщика.
                try { t.Priority = ThreadPriority.Highest; } catch { }
            }
            _threads[i] = t;
        }
        for (int i = 0; i < _threads.Length; i++)
        {
            try { _threads[i].Start(); }
            catch { Interlocked.Increment(ref _errors); }
        }
    }

    public static CpuInstructionSet Resolve(CpuInstructionSet requested)
    {
        switch (requested)
        {
            case CpuInstructionSet.Sse2:
                return CpuInstructionSet.Sse2;
            case CpuInstructionSet.Avx:
                return Avx.IsSupported ? CpuInstructionSet.Avx : Fallback();
            case CpuInstructionSet.Avx2:
                return Avx2.IsSupported ? CpuInstructionSet.Avx2 : Fallback();
            case CpuInstructionSet.Fma:
                return Fma.IsSupported && Avx.IsSupported ? CpuInstructionSet.Fma : Fallback();
            case CpuInstructionSet.Auto:
            default:
                if (Fma.IsSupported && Avx.IsSupported) return CpuInstructionSet.Fma;
                if (Avx2.IsSupported) return CpuInstructionSet.Avx2;
                if (Avx.IsSupported) return CpuInstructionSet.Avx;
                return CpuInstructionSet.Sse2;
        }
    }

    private static CpuInstructionSet Fallback()
    {
        if (Avx2.IsSupported) return CpuInstructionSet.Avx2;
        if (Avx.IsSupported) return CpuInstructionSet.Avx;
        return CpuInstructionSet.Sse2;
    }

    private void Worker(int index)
    {
        try
        {
            double seed = 1.0 + index * 0.5;
            double expected = ComputeChunk(_isa, seed, _chunkIterations);
            double tolerance = Math.Abs(expected) * 1e-9 + 1e-6;
            while (!_stop)
            {
                _modulator?.Throttle();
                if (_stop) break;
                double sum = ComputeChunk(_isa, seed, _chunkIterations);
                if (double.IsNaN(sum) || double.IsInfinity(sum) || Math.Abs(sum - expected) > tolerance)
                    Interlocked.Increment(ref _errors);
            }
        }
        catch
        {
            Interlocked.Increment(ref _errors);
        }
    }

    private static double ComputeChunk(CpuInstructionSet isa, double seed, int iterations)
    {
        switch (isa)
        {
            case CpuInstructionSet.Fma:
            {
                Vector256<double> v = Vector256.Create(seed, seed + 1.0, seed + 2.0, seed + 3.0);
                Vector256<double> mul = Vector256.Create(1.0000001, 0.9999999, 1.0000002, 0.9999998);
                Vector256<double> add = Vector256.Create(0.1, -0.1, 0.2, -0.2);
                for (int i = 0; i < iterations; i++)
                    v = Fma.MultiplyAdd(v, mul, add); // Vector256 double FMA (Vector256.FusedMultiplyAdd does not exist in .NET 8)
                return v.GetElement(0) + v.GetElement(1) + v.GetElement(2) + v.GetElement(3);
            }
            case CpuInstructionSet.Avx2:
            case CpuInstructionSet.Avx:
            {
                Vector256<double> v = Vector256.Create(seed, seed + 1.0, seed + 2.0, seed + 3.0);
                Vector256<double> mul = Vector256.Create(1.0000001, 0.9999999, 1.0000002, 0.9999998);
                Vector256<double> add = Vector256.Create(0.1, -0.1, 0.2, -0.2);
                for (int i = 0; i < iterations; i++)
                    v = Vector256.Add(Vector256.Multiply(v, mul), add);
                return v.GetElement(0) + v.GetElement(1) + v.GetElement(2) + v.GetElement(3);
            }
            default:
            {
                Vector128<float> v = Vector128.Create((float)seed, (float)(seed + 1.0), (float)(seed + 2.0), (float)(seed + 3.0));
                Vector128<float> mul = Vector128.Create(1.0000001f, 0.9999999f, 1.0000002f, 0.9999998f);
                Vector128<float> add = Vector128.Create(0.1f, -0.1f, 0.2f, -0.2f);
                for (int i = 0; i < iterations; i++)
                    v = Sse.Add(Sse.Multiply(v, mul), add);
                return v.GetElement(0) + v.GetElement(1) + v.GetElement(2) + v.GetElement(3);
            }
        }
    }

    public void Stop()
    {
        _stop = true;
        foreach (var t in _threads)
        {
            try
            {
                if (t != null && t.IsAlive) t.Join(2000);
            }
            catch { }
        }
    }

    public void Dispose() => Stop();
}
