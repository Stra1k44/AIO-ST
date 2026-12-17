using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AIO.St.Core.Models;
using AIO.St.Core.Services;

namespace AIO.St.App.Views;

/// <summary>
/// Always-on-top frameless overlay showing CPU/GPU temperature and load.
/// Polls <see cref="ISensorService"/> once per second in the background;
/// closes with the main window (no close button on purpose), dragged with the mouse.
/// </summary>
public partial class OsdWindow : Window
{
    private readonly ISensorService _sensors;
    private readonly DispatcherTimer _timer;
    private bool _busy;
    private bool _placed;

    public OsdWindow(ISensorService sensors)
    {
        _sensors = sensors ?? throw new ArgumentNullException(nameof(sensors));
        InitializeComponent();

        // Default position: top-right corner of the primary screen work area.
        PlaceTopRight();

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += OnTick;

        Loaded += OnLoaded;
        IsVisibleChanged += OnIsVisibleChanged;
        Closed += OnClosed;
    }

    private void PlaceTopRight()
    {
        try
        {
            double left = SystemParameters.PrimaryScreenWidth - 280;
            double top = 24;
            if (left < 0) left = 0;
            Left = left;
            Top = top;
        }
        catch
        {
            Left = 0;
            Top = 0;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Re-apply the default position only for the very first show; afterwards
        // the user may have dragged the overlay elsewhere.
        if (!_placed)
        {
            _placed = true;
            PlaceTopRight();
        }
        if (!_timer.IsEnabled) _timer.Start();
        UpdateText();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        try
        {
            if (IsVisible)
            {
                if (!_timer.IsEnabled) _timer.Start();
                UpdateText();
            }
            else
            {
                _timer.Stop();
            }
        }
        catch { }
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch { /* mouse already released */ }
    }

    private void OnTick(object? sender, EventArgs e) => UpdateText();

    private async void UpdateText()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            double? cpuT = null, cpuL = null, gpuT = null, gpuL = null;
            await Task.Run(() =>
            {
                try
                {
                    _sensors.Update();
                    (cpuT, cpuL, gpuT, gpuL) = ReadSensors(_sensors.GetAll());
                }
                catch { /* no sensors — keep nulls */ }
            });

            string text = Format(cpuT, cpuL, gpuT, gpuL);
            if (!string.Equals(OsdText.Text, text, StringComparison.Ordinal))
                OsdText.Text = text;
        }
        catch { }
        finally { _busy = false; }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try { _timer.Stop(); } catch { }
        try { _timer.Tick -= OnTick; } catch { }
    }

    /// <summary>
    /// Picks max CPU/GPU temperatures and loads. Sensor classification matches
    /// AlertsService: GPU hardware (GPU/NVIDIA/Radeon/GeForce/Graphics) wins over
    /// CPU hardware (CPU/Processor/Core/Ryzen, or sensor name starting with CPU).
    /// The sensor service is owned by the main window and is not disposed here.
    /// </summary>
    internal static (double? CpuTemp, double? CpuLoad, double? GpuTemp, double? GpuLoad) ReadSensors(
        IReadOnlyList<SensorItem>? items)
    {
        double? cpuT = null, cpuL = null, gpuT = null, gpuL = null;
        if (items is null) return (null, null, null, null);

        foreach (var s in items)
        {
            if (s is null) continue;
            if (s.Kind != SensorKind.Temperature && s.Kind != SensorKind.Load) continue;
            double val = s.Value;
            if (double.IsNaN(val) || double.IsInfinity(val)) continue;
            if (s.Kind == SensorKind.Temperature && val <= 0) continue;
            if (s.Kind == SensorKind.Load && (val < 0 || val > 100.5)) continue;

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
                if (s.Kind == SensorKind.Temperature) gpuT = Max(gpuT, val);
                else gpuL = Max(gpuL, val);
            }
            else if (isCpu)
            {
                if (s.Kind == SensorKind.Temperature) cpuT = Max(cpuT, val);
                else cpuL = Max(cpuL, val);
            }
        }

        return (cpuT, cpuL, gpuT, gpuL);
    }

    private static double Max(double? current, double value) =>
        current.HasValue && current.Value >= value ? current.Value : value;

    internal static string Format(double? cpuT, double? cpuL, double? gpuT, double? gpuL)
    {
        string cpu = Join(cpuT, cpuL);
        string gpu = Join(gpuT, gpuL);
        if (cpu.Length == 0 && gpu.Length == 0) return "CPU —";
        if (cpu.Length == 0) cpu = "—";
        if (gpu.Length == 0) gpu = "—";
        return $"CPU {cpu}  |  GPU {gpu}";
    }

    private static string Join(double? temp, double? load)
    {
        if (!temp.HasValue && !load.HasValue) return string.Empty;
        string t = temp.HasValue ? string.Format("{0:0}°C", temp.Value) : "—";
        string l = load.HasValue ? string.Format("{0:0}%", load.Value) : "—";
        return t + " " + l;
    }
}
