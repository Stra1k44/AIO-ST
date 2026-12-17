using System.Globalization;
using System.Windows.Threading;
using AIO.St.App.Localization;
using AIO.St.Core.Models;
using AIO.St.Core.Services;

namespace AIO.St.App.Services;

/// <summary>
/// Watches CPU/GPU temperatures once per second and raises a notification when a
/// configured threshold is exceeded. Per-sensor rules: at most one alert per 60 s and
/// re-arming only after the temperature drops 5 °C below the threshold (hysteresis).
/// Never throws to the caller.
/// </summary>
public sealed class AlertsService : IDisposable
{
    public const double HysteresisC = 5.0;
    public const double MinLimitC = 30.0;
    public const double MaxLimitC = 120.0;
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);

    private sealed class SensorState
    {
        public bool Armed = true;
        public DateTime LastAlertUtc = DateTime.MinValue;
    }

    private readonly ISensorService _sensors;
    private readonly Action<string, string> _notify;
    private readonly DispatcherTimer _timer;
    private readonly SensorState _cpuState = new();
    private readonly SensorState _gpuState = new();
    private bool _busy;
    private bool _disposed;

    /// <summary>Last sampled CPU temperature, °C (null — no CPU temperature sensor).</summary>
    public double? CpuTempC { get; private set; }

    /// <summary>Last sampled GPU temperature, °C (null — no GPU temperature sensor).</summary>
    public double? GpuTempC { get; private set; }

    public AlertsService(ISensorService sensors, Action<string, string> notify)
    {
        _sensors = sensors ?? throw new ArgumentNullException(nameof(sensors));
        _notify = notify ?? throw new ArgumentNullException(nameof(notify));
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += OnTick;
    }

    public void Start()
    {
        if (_disposed) return;
        _timer.Start();
    }

    public void Stop()
    {
        try { _timer.Stop(); } catch { }
    }

    private async void OnTick(object? sender, EventArgs e)
    {
        if (_busy || _disposed) return;
        _busy = true;
        try
        {
            double? cpu = null, gpu = null;
            await Task.Run(() =>
            {
                try
                {
                    _sensors.Update();
                    (cpu, gpu) = ReadTemperatures(_sensors.GetAll());
                }
                catch { /* no sensors — keep nulls */ }
            });

            if (_disposed) return;
            CpuTempC = cpu;
            GpuTempC = gpu;

            Evaluate(_cpuState, cpu, AppSettings.CpuTempLimitC, "alert_cpu_temp");
            Evaluate(_gpuState, gpu, AppSettings.GpuTempLimitC, "alert_gpu_temp");
        }
        catch { }
        finally { _busy = false; }
    }

    private void Evaluate(SensorState state, double? tempC, double limitC, string messageKey)
    {
        if (!tempC.HasValue) return;
        double t = tempC.Value;
        if (double.IsNaN(t) || double.IsInfinity(t)) return;

        if (limitC < MinLimitC || limitC > MaxLimitC)
        {
            state.Armed = true;
            return;
        }

        // Hysteresis: re-arm only after the temperature drops 5 °C below the threshold.
        if (t < limitC - HysteresisC)
        {
            state.Armed = true;
            return;
        }

        if (t <= limitC) return;
        if (!AppSettings.AlertsEnabled) return;
        if (!state.Armed) return;

        var now = DateTime.UtcNow;
        if (now - state.LastAlertUtc < Cooldown) return;

        state.LastAlertUtc = now;
        state.Armed = false;

        string message;
        try
        {
            var fmt = Loc.Instance[messageKey];
            message = string.Format(
                CultureInfo.CurrentCulture,
                fmt,
                t.ToString("0", CultureInfo.CurrentCulture),
                limitC.ToString("0.#", CultureInfo.CurrentCulture));
        }
        catch
        {
            message = $"CPU/GPU {t:0} °C";
        }

        try { _notify("AIO-ST", message); } catch { }
    }

    /// <summary>
    /// Picks the maximum CPU temperature and the maximum GPU temperature from a sensor list.
    /// Classification matches the stress dashboard: GPU hardware (GPU/NVIDIA/Radeon/GeForce/
    /// Graphics) wins over CPU hardware (CPU/Processor/Core/Ryzen, or sensor name starting with CPU).
    /// </summary>
    internal static (double? Cpu, double? Gpu) ReadTemperatures(IReadOnlyList<SensorItem>? items)
    {
        double? cpuPref = null, cpuFallback = null, gpu = null;
        if (items is null) return (null, null);

        foreach (var s in items)
        {
            if (s is null || s.Kind != SensorKind.Temperature) continue;
            double val = s.Value;
            if (double.IsNaN(val) || double.IsInfinity(val) || val <= 0) continue;

            string hw = s.Hardware ?? string.Empty;
            string name = s.Name ?? string.Empty;

            bool isGpu = hw.Contains("GPU", StringComparison.OrdinalIgnoreCase)
                         || hw.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)
                         || hw.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
                         || hw.Contains("GeForce", StringComparison.OrdinalIgnoreCase)
                         || hw.Contains("Graphics", StringComparison.OrdinalIgnoreCase);

            bool isCpu = !isGpu && (hw.Contains("CPU", StringComparison.OrdinalIgnoreCase)
                                    || hw.Contains("Processor", StringComparison.OrdinalIgnoreCase)
                                    || hw.Contains("Core", StringComparison.OrdinalIgnoreCase)
                                    || hw.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)
                                    || name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase));

            if (isGpu)
            {
                gpu = Max(gpu, val);
            }
            else if (isCpu)
            {
                // "Distance to TjMax" is headroom, not a temperature — skip it; prefer Package / Core Max / Tctl / Tdie.
                if (name.Contains("Distance", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("TjMax", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (name.Contains("Package", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Core Max", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
                    cpuPref = Max(cpuPref, val);
                else
                    cpuFallback = Max(cpuFallback, val);
            }
        }

        return (cpuPref ?? cpuFallback, gpu);
    }

    private static double Max(double? current, double value) =>
        current.HasValue && current.Value >= value ? current.Value : value;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _timer.Stop(); } catch { }
        try { _timer.Tick -= OnTick; } catch { }
    }
}
