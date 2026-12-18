using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using AIO.St.Core.Services;

namespace AIO.St.App.Views;

/// <summary>
/// Compact 240×74 desktop widget for small screens: two rows (CPU / GPU) with
/// temperature and load, dark semi-transparent rounded background, always on top.
/// Draggable with the mouse; the position is stored in <see cref="AppSettings.WidgetX"/>/
/// <see cref="AppSettings.WidgetY"/> and persisted to widget.json.
/// Polls the shared <see cref="ISensorService"/> every 1.5 s (not disposed here).
/// </summary>
public partial class WidgetWindow : Window
{
    public const double WidgetWidth = 240;
    public const double WidgetHeight = 74;
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(1500);

    private readonly ISensorService _sensors;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _saveTimer;
    private bool _busy;
    private bool _placed;

    public WidgetWindow(ISensorService sensors)
    {
        _sensors = sensors ?? throw new ArgumentNullException(nameof(sensors));
        InitializeComponent();

        Width = WidgetWidth;
        Height = WidgetHeight;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = RefreshInterval
        };
        _timer.Tick += OnTick;

        // Debounce position saves: LocationChanged fires many times during a drag.
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _saveTimer.Tick += OnSaveTimerTick;

        Loaded += OnLoaded;
        IsVisibleChanged += OnIsVisibleChanged;
        LocationChanged += OnLocationChanged;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_placed)
        {
            _placed = true;
            PlaceFromSettings();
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
        try
        {
            DragMove();
        }
        catch { /* mouse already released */ }
        SavePosition();
    }

    private void OnLocationChanged(object? sender, EventArgs e)
    {
        if (!_placed) return; // initial placement — nothing to persist yet
        try
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }
        catch { }
    }

    private void OnSaveTimerTick(object? sender, EventArgs e)
    {
        try { _saveTimer.Stop(); } catch { }
        SavePosition();
    }

    /// <summary>Applies the saved position (clamped to the virtual screen) or the default bottom-right corner.</summary>
    private void PlaceFromSettings()
    {
        double left, top;
        var va = SystemParameters.WorkArea;

        if (AppSettings.WidgetX.HasValue && AppSettings.WidgetY.HasValue)
        {
            left = AppSettings.WidgetX.Value;
            top = AppSettings.WidgetY.Value;
        }
        else
        {
            left = va.Right - Width - 24;
            top = va.Bottom - Height - 24;
        }

        // Keep the widget reachable even if a monitor was removed / resolution changed.
        double minLeft = SystemParameters.VirtualScreenLeft;
        double minTop = SystemParameters.VirtualScreenTop;
        double maxLeft = minLeft + SystemParameters.VirtualScreenWidth - Width;
        double maxTop = minTop + SystemParameters.VirtualScreenHeight - Height;
        if (maxLeft < minLeft) maxLeft = minLeft;
        if (maxTop < minTop) maxTop = minTop;
        Left = Math.Clamp(left, minLeft, maxLeft);
        Top = Math.Clamp(top, minTop, maxTop);
    }

    private void SavePosition()
    {
        try
        {
            AppSettings.WidgetX = Left;
            AppSettings.WidgetY = Top;
            AppSettings.SaveWidgetSettings();
        }
        catch { }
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
                    var items = _sensors.GetAll();
                    (cpuT, gpuT) = AlertsService.ReadTemperatures(items);
                    (cpuL, gpuL) = ReadLoads(items);
                }
                catch { /* no sensors — keep nulls */ }
            });

            string cpu = FormatRow(cpuT, cpuL);
            if (!string.Equals(CpuText.Text, cpu, StringComparison.Ordinal))
                CpuText.Text = cpu;
            string gpu = FormatRow(gpuT, gpuL);
            if (!string.Equals(GpuText.Text, gpu, StringComparison.Ordinal))
                GpuText.Text = gpu;
        }
        catch { }
        finally { _busy = false; }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try { _timer.Stop(); } catch { }
        try { _timer.Tick -= OnTick; } catch { }
        try { _saveTimer.Stop(); } catch { }
        try { _saveTimer.Tick -= OnSaveTimerTick; } catch { }
        try { LocationChanged -= OnLocationChanged; } catch { }
    }

    /// <summary>
    /// Picks CPU/GPU load sensors. Preferred names (LibreHardwareMonitor):
    /// 「CPU Total」 for the CPU (any load sensor named "Total" on CPU hardware as fallback)
    /// and 「GPU Core」 for the GPU (fallback "D3D 3D"). Classification matches
    /// <see cref="AlertsService"/>: GPU hardware wins over CPU hardware.
    /// </summary>
    internal static (double? CpuLoad, double? GpuLoad) ReadLoads(IReadOnlyList<SensorItem>? items)
    {
        double? cpuPref = null, cpuFallback = null, gpuPref = null, gpuFallback = null;
        if (items is null) return (null, null);

        foreach (var s in items)
        {
            if (s is null || s.Kind != SensorKind.Load) continue;
            double val = s.Value;
            if (double.IsNaN(val) || double.IsInfinity(val) || val < 0 || val > 100.5) continue;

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
                if (name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
                    gpuPref = Max(gpuPref, val);
                else if (name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase))
                    gpuFallback = Max(gpuFallback, val);
            }
            else if (isCpu)
            {
                if (name.Contains("CPU Total", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                    cpuPref = Max(cpuPref, val);
                else
                    cpuFallback = Max(cpuFallback, val);
            }
        }

        return (cpuPref ?? cpuFallback, gpuPref ?? gpuFallback);
    }

    private static double Max(double? current, double value) =>
        current.HasValue && current.Value >= value ? current.Value : value;

    internal static string FormatRow(double? temp, double? load)
    {
        if (!temp.HasValue && !load.HasValue) return "—";
        string t = temp.HasValue ? string.Format("{0:0}°C", temp.Value) : "—";
        string l = load.HasValue ? string.Format("{0:0}%", load.Value) : "—";
        return t + " " + l;
    }
}
