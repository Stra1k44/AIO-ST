using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using AIO.St.Core.Services;

namespace AIO.St.App.Views;

/// <summary>
/// Always-on-top frameless overlay showing CPU/GPU temperature and load, plus a compact
/// rolling 60 s mini-graph (CPU cyan, GPU orange; auto-scaled Y). Polls
/// <see cref="ISensorService"/> every 1.5 s in the background; closes with the main window
/// (no close button on purpose), dragged with the mouse. Right-click toggles graph mode,
/// persisted in <see cref="AppSettings.OsdGraphEnabled"/>.
/// </summary>
public partial class OsdWindow : Window
{
    /// <summary>Graph refresh / history step: 40 samples cover the 60 s window.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(1500);

    private const double PlotLeft = 26;
    private const double PlotRight = 236;
    private const double PlotTop = 4;
    private const double PlotBottom = 58;

    private readonly ISensorService _sensors;
    private readonly DispatcherTimer _timer;
    private readonly OsdGraphModel _graphModel = new();
    private bool _busy;
    private bool _placed;
    private bool _graphEnabled = true;

    public OsdWindow(ISensorService sensors)
    {
        _sensors = sensors ?? throw new ArgumentNullException(nameof(sensors));
        InitializeComponent();

        // Default position: top-right corner of the primary screen work area.
        PlaceTopRight();

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = RefreshInterval
        };
        _timer.Tick += OnTick;

        try { _graphEnabled = AppSettings.OsdGraphEnabled; }
        catch { _graphEnabled = true; }
        ApplyGraphVisibility();

        Loaded += OnLoaded;
        IsVisibleChanged += OnIsVisibleChanged;
        Closed += OnClosed;
    }

    /// <summary>Whether the mini-graph is currently shown.</summary>
    public bool IsGraphEnabled => _graphEnabled;

    private void PlaceTopRight()
    {
        try
        {
            double left = SystemParameters.PrimaryScreenWidth - 290;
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
        ApplyGraphVisibility();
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

    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        try { OsdGraphMenuItem.IsChecked = _graphEnabled; } catch { }
    }

    private void OnToggleGraphClick(object sender, RoutedEventArgs e)
    {
        try
        {
            SetGraphEnabled(!_graphEnabled, persist: true);
        }
        catch { }
    }

    /// <summary>Switches graph mode, optionally persists it, and resizes the content.</summary>
    public void SetGraphEnabled(bool enabled, bool persist)
    {
        _graphEnabled = enabled;
        if (persist)
        {
            try { AppSettings.OsdGraphEnabled = enabled; } catch { }
        }
        ApplyGraphVisibility();
        if (enabled)
        {
            try { RenderGraph(DateTime.Now); } catch { }
        }
    }

    private void ApplyGraphVisibility()
    {
        try
        {
            var vis = _graphEnabled ? Visibility.Visible : Visibility.Collapsed;
            LegendPanel.Visibility = vis;
            GraphHost.Visibility = vis;
            if (OsdGraphMenuItem is not null)
            {
                OsdGraphMenuItem.IsChecked = _graphEnabled;
                OsdGraphMenuItem.Header = _graphEnabled ? "С графиком" : "Без графика";
            }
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
                    (cpuT, cpuL, gpuT, gpuL) = ReadSensors(_sensors.GetAll());
                }
                catch { /* no sensors — keep nulls */ }
            });

            string text = Format(cpuT, cpuL, gpuT, gpuL);
            if (!string.Equals(OsdText.Text, text, StringComparison.Ordinal))
                OsdText.Text = text;

            DateTime now = DateTime.Now;
            _graphModel.Add(cpuT, cpuL, gpuT, gpuL, now);
            if (_graphEnabled) RenderGraph(now);
        }
        catch { }
        finally { _busy = false; }
    }

    /// <summary>Redraws polylines, fills, dots and min/max labels from the history model.</summary>
    internal void RenderGraph(DateTime now)
    {
        try
        {
            OsdGraphRender r = _graphModel.Build(now, PlotLeft, PlotTop, PlotRight - PlotLeft, PlotBottom - PlotTop);
            if (!r.HasData)
            {
                GraphEmpty.Visibility = Visibility.Visible;
                MaxLabel.Text = string.Empty;
                MinLabel.Text = string.Empty;
                GraphRangeText.Text = string.Empty;
                SetSeries(CpuLine, CpuFill, CpuDot, Array.Empty<OsdPoint>(), null);
                SetSeries(GpuLine, GpuFill, GpuDot, Array.Empty<OsdPoint>(), null);
                return;
            }

            GraphEmpty.Visibility = Visibility.Collapsed;
            MaxLabel.Text = r.MaxLabel;
            MinLabel.Text = r.MinLabel;
            GraphRangeText.Text = r.UsingLoad ? "нагрузка, %" : "темп., °C";
            SetSeries(CpuLine, CpuFill, CpuDot, r.CpuPoints, r.CpuLast);
            SetSeries(GpuLine, GpuFill, GpuDot, r.GpuPoints, r.GpuLast);
        }
        catch { }
    }

    private static void SetSeries(
        Polyline line,
        Polygon fill,
        Ellipse dot,
        IReadOnlyList<OsdPoint> points,
        OsdPoint? last)
    {
        if (points.Count == 0)
        {
            line.Points = new PointCollection();
            fill.Points = new PointCollection();
            line.Visibility = Visibility.Collapsed;
            fill.Visibility = Visibility.Collapsed;
            dot.Visibility = Visibility.Collapsed;
            return;
        }

        var linePoints = new PointCollection(points.Count);
        foreach (var p in points) linePoints.Add(new Point(p.X, p.Y));
        line.Points = linePoints;
        line.Visibility = points.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;

        if (points.Count >= 2)
        {
            var fillPoints = new PointCollection(points.Count + 2);
            foreach (var p in points) fillPoints.Add(new Point(p.X, p.Y));
            fillPoints.Add(new Point(points[^1].X, PlotBottom));
            fillPoints.Add(new Point(points[0].X, PlotBottom));
            fill.Points = fillPoints;
            fill.Visibility = Visibility.Visible;
        }
        else
        {
            fill.Points = new PointCollection();
            fill.Visibility = Visibility.Collapsed;
        }

        if (last.HasValue)
        {
            Canvas.SetLeft(dot, last.Value.X - dot.Width / 2);
            Canvas.SetTop(dot, last.Value.Y - dot.Height / 2);
            dot.Visibility = Visibility.Visible;
        }
        else
        {
            dot.Visibility = Visibility.Collapsed;
        }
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
