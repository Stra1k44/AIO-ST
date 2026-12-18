using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

/// <summary>
/// Упрощённый Linpack (HPL-like): каждый поток LU-факторизует свою плотную
/// матрицу N×N double с частичным выбором ведущего элемента (row-major, unsafe +
/// SIMD по внутреннему циклу). Детерминированные матрицы: контрольная сумма
/// факторов L/U и pivot-последовательности сверяется с эталоном первого прохода;
/// NaN/Inf в факторах или нулевой/нефинитный pivot = ошибка.
/// </summary>
public sealed class CpuLinpackStressEngine : IStressEngine, IStressErrorCounter
{
    // 1200: одна LU-факторизация ~0.2–1 с на поток (11.5 МБ на матрицу).
    private const int MatrixSize = 1200;
    private const int MaxWorkerThreads = 64; // ограничение памяти: 64 * 11.5 МБ ~ 0.74 ГБ

    // Windows 11 Power Throttling: не даём фоновому процессу уйти на E-ядра.
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr hProcess, int infoClass, ref PowerThrottlingState info, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }

    static CpuLinpackStressEngine()
    {
        try
        {
            var state = new PowerThrottlingState { Version = 1, ControlMask = 1, StateMask = 0 };
            SetProcessInformation(Process.GetCurrentProcess().Handle, 4, ref state,
                Marshal.SizeOf<PowerThrottlingState>());
        }
        catch { }
    }

    public StressKind Kind => StressKind.Linpack;

    private volatile LinpackLoad? _load;

    public int ErrorCount => _load?.Errors ?? 0;

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        var samples = new List<StressSample>();
        int errors = 0;
        bool stoppedByTemp = false;
        var sw = Stopwatch.StartNew();
        TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);

        try
        {
            var mod = StressLoadModulator.Ensure(cfg);
            bool extreme = cfg.Mode == StressMode.Extreme;
            using (var load = new LinpackLoad(cfg.Threads, ct, mod, extreme))
            {
                _load = load;
                double lastThermal = -10, temp = 0;
                while (sw.Elapsed < duration && !ct.IsCancellationRequested)
                {
                    if (sw.Elapsed.TotalSeconds - lastThermal >= 2.0)
                    {
                        lastThermal = sw.Elapsed.TotalSeconds;
                        temp = ThermalMonitor.ReadTempC();
                    }
                    if (cfg.MaxTemperatureC > 0 && temp > cfg.MaxTemperatureC)
                    {
                        stoppedByTemp = true;
                        break;
                    }

                    var s = new StressSample
                    {
                        Seconds = sw.Elapsed.TotalSeconds,
                        CpuLoadPct = mod?.CurrentLoadPct ?? 100.0
                    };
                    samples.Add(s);
                    ProgressUtil.Report(progress, s);

                    if (ct.WaitHandle.WaitOne(200)) break;
                }
                errors += load.Errors;
            }
        }
        catch
        {
            errors++;
        }
        finally
        {
            _load = null;
        }

        return ResultBuilder.Build(StressKind.Linpack, sw.Elapsed, errors, samples, stoppedByTemp, 0, "",
            mode: cfg.Mode, loadType: cfg.LoadType);
    }

    private sealed class LinpackLoad : IDisposable
    {
        private readonly Thread[] _threads;
        private readonly CancellationToken _ct;
        private readonly StressLoadModulator? _modulator;
        private readonly int _checkMask;
        private volatile bool _stop;
        private int _errors;

        public int Errors => Volatile.Read(ref _errors);

        public LinpackLoad(int threads, CancellationToken ct, StressLoadModulator? modulator = null, bool extreme = false)
        {
            _ct = ct;
            _modulator = modulator;
            // Extreme: реже проверки остановки внутри LU (каждые 64 k вместо 16) + приоритет Highest.
            _checkMask = extreme ? 63 : 15;
            int count = threads <= 0 ? Environment.ProcessorCount : threads;
            count = Math.Clamp(count, 1, MaxWorkerThreads);
            _threads = new Thread[count];
            for (int i = 0; i < count; i++)
            {
                int index = i;
                var t = new Thread(() => Worker(index))
                {
                    IsBackground = true,
                    Name = $"AIO-ST CPU linpack stress {index}"
                };
                if (extreme)
                {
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

        private void Worker(int index)
        {
            try
            {
                int seed = 313 + index * 17;
                int n = MatrixSize;
                double[] a = new double[n * n];
                int[] piv = new int[n];

                bool haveExpected = false;
                ulong expected = 0;

                while (!_stop && !_ct.IsCancellationRequested)
                {
                    // Variable: в фазе паузы не начинаем новое LU-разложение.
                    if (_modulator != null)
                    {
                        _modulator.Throttle(_ct);
                        if (_stop || _ct.IsCancellationRequested) break;
                    }
                    FillMatrix(a, n, seed);
                    var status = LuFactorize(a, n, piv, out ulong sum, out bool nonFinite);
                    if (status == 2) break; // запрошена остановка посреди разложения
                    if (status != 0 || nonFinite)
                    {
                        Interlocked.Increment(ref _errors);
                        continue;
                    }

                    if (!haveExpected)
                    {
                        expected = sum;
                        haveExpected = true;
                    }
                    else if (sum != expected)
                    {
                        Interlocked.Increment(ref _errors);
                    }
                }
            }
            catch
            {
                Interlocked.Increment(ref _errors);
            }
        }

        /// <summary>Диагонально доминирующая детерминированная матрица (устойчива к ошибкам округления).</summary>
        private static void FillMatrix(double[] a, int n, int seed)
        {
            // Внедиагональные элементы в [-1, 1], диагональ + 4*N: строгая диагональная доминантность.
            double diagBase = 4.0 * n;
            for (int i = 0; i < n; i++)
            {
                int row = i * n;
                uint rowSeed = unchecked((uint)(seed * 131 + i * 977 + 1));
                for (int j = 0; j < n; j++)
                {
                    rowSeed ^= rowSeed << 13;
                    rowSeed ^= rowSeed >> 17;
                    rowSeed ^= rowSeed << 5;
                    double v = (rowSeed & 0xFFFF) * (2.0 / 65535.0) - 1.0;
                    a[row + j] = i == j ? v + diagBase : v;
                }
            }
        }

        /// <summary>
        /// LU-разложение с частичным выбором ведущего элемента (in-place).
        /// Возвращает 0 при успехе; 1 при вырожденном/нефинитном pivot.
        /// checksum — детерминированная сумма элементов LU и pivot-индексов.
        /// </summary>
        private unsafe int LuFactorize(double[] a, int n, int[] piv, out ulong checksum, out bool nonFinite)
        {
            nonFinite = false;
            checksum = 0;

            fixed (double* pa = a)
            {
                for (int k = 0; k < n; k++)
                {
                    // Остановка посреди разложения, чтобы не ждать полный проход LU при Ctrl+C/лимите.
                    // Variable: здесь же duty-cycle модулятор (спит в паузе, работает в окне 15%).
                    if ((k & _checkMask) == 0)
                    {
                        if (_stop || _ct.IsCancellationRequested) return 2;
                        if (_modulator != null)
                        {
                            _modulator.Throttle(_ct);
                            if (_stop || _ct.IsCancellationRequested) return 2;
                        }
                    }

                    // Поиск максимального по модулю pivot в столбце k.
                    int p = k;
                    double maxAbs = Math.Abs(pa[(long)k * n + k]);
                    for (int i = k + 1; i < n; i++)
                    {
                        double v = Math.Abs(pa[(long)i * n + k]);
                        if (double.IsNaN(v) || double.IsInfinity(v)) { nonFinite = true; return 1; }
                        if (v > maxAbs) { maxAbs = v; p = i; }
                    }
                    if (!(maxAbs > 0.0) || double.IsNaN(maxAbs) || double.IsInfinity(maxAbs)) return 1;

                    piv[k] = p;
                    if (p != k)
                    {
                        double* rk = pa + (long)k * n;
                        double* rp = pa + (long)p * n;
                        int j = 0;
                        for (; j + 4 <= n; j += 4)
                        {
                            double t0 = rk[j], t1 = rk[j + 1], t2 = rk[j + 2], t3 = rk[j + 3];
                            rk[j] = rp[j]; rk[j + 1] = rp[j + 1]; rk[j + 2] = rp[j + 2]; rk[j + 3] = rp[j + 3];
                            rp[j] = t0; rp[j + 1] = t1; rp[j + 2] = t2; rp[j + 3] = t3;
                        }
                        for (; j < n; j++)
                        {
                            double t = rk[j];
                            rk[j] = rp[j];
                            rp[j] = t;
                        }
                    }

                    double* pivotRow = pa + (long)k * n;
                    double diag = pivotRow[k];
                    if (!(diag != 0.0) || double.IsNaN(diag) || double.IsInfinity(diag)) return 1;
                    double invDiag = 1.0 / diag;

                    int vecCount = Vector<double>.Count;
                    int tailStart = n - (n - (k + 1)) % vecCount;

                    for (int i = k + 1; i < n; i++)
                    {
                        double* row = pa + (long)i * n;
                        double factor = row[k] * invDiag;
                        if (double.IsNaN(factor) || double.IsInfinity(factor)) { nonFinite = true; return 1; }
                        row[k] = factor;

                        int j = k + 1;
                        for (; j < tailStart; j += vecCount)
                        {
                            var vr = new Vector<double>(new ReadOnlySpan<double>(row + j, vecCount));
                            var vp = new Vector<double>(new ReadOnlySpan<double>(pivotRow + j, vecCount));
                            (vr - vp * factor).CopyTo(new Span<double>(row + j, vecCount));
                        }
                        for (; j < n; j++)
                        {
                            row[j] -= factor * pivotRow[j];
                        }
                    }
                }

                // Контрольная сумма всех элементов L/U (битовая, детерминированная) + проверка на NaN/Inf.
                ulong sum = 0;
                long total = (long)n * n;
                for (long idx = 0; idx < total; idx++)
                {
                    double v = pa[idx];
                    if (double.IsNaN(v) || double.IsInfinity(v)) { nonFinite = true; return 1; }
                    sum = unchecked(sum * 1099511628211UL ^ (ulong)BitConverter.DoubleToInt64Bits(v));
                }
                // Диагональ U не должна быть нулевой (матрица невырождена по построению).
                for (int k = 0; k < n; k++)
                {
                    double d = pa[(long)k * n + k];
                    if (d == 0.0) return 1;
                    sum = unchecked(sum * 1099511628211UL ^ (ulong)(uint)piv[k]);
                }
                checksum = sum;
                return 0;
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
}
