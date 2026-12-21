using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AIO.St.Core.Models;

namespace AIO.St.App.Controls;

public sealed class ChartSeries
{
    public string Name { get; set; } = string.Empty;
    public Color Color { get; set; } = Color.FromRgb(0x4F, 0x8C, 0xFF);
    public List<double> Values { get; set; } = new();

    /// <summary>Optional timestamps for the time axis (same length as Values or null).</summary>
    public List<DateTime>? Times { get; set; }

    /// <summary>Optional explicit sensor kind for vertical auto-scaling. When null, inferred from Unit/Name.</summary>
    public SensorKind? Kind { get; set; }

    /// <summary>Optional unit hint (e.g. "%", "°C", "V", "MHz", "RPM", "W").</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>Per-series upper bound used when series of different kinds are combined (0 = not set).</summary>
    public double Scale { get; set; }
}

/// <summary>
/// Lightweight line chart rendered directly with DrawingContext (no third-party libs).
/// Vertical scale is chosen automatically per series type/data (falls back to 0..100).
/// Shows a time axis (X) and a sensor/unit title (Y). History is scrollable: mouse wheel
/// or click-drag left/right moves the visible window (150 points by default).
/// </summary>
public sealed class SimpleChart : FrameworkElement
{
    private enum ScaleKind { Unknown, Load, Temperature, Voltage, Clock, Fan, Power }

    /// <summary>How many points are visible in the scroll window.</summary>
    public const int WindowPoints = 150;

    private readonly List<ChartSeries> _series = new();

    private int _shift;   // 0 = follow the latest data; > 0 = scrolled back by N points
    private int _count;   // max number of points in the series at the last SetSeries
    private Rect _plotRect;

    private bool _dragging;
    private double _dragX0;
    private int _dragShift0;

    public SimpleChart()
    {
        ClipToBounds = true;
        Focusable = false;
        MouseWheel += OnMouseWheel;
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        LostMouseCapture += (_, _) => { _dragging = false; };
    }

    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series), typeof(IEnumerable<ChartSeries>), typeof(SimpleChart),
        new PropertyMetadata(null, OnSeriesPropertyChanged));

    /// <summary>Bindable series (used from DataTemplates; SetSeries still works directly).</summary>
    public IEnumerable<ChartSeries>? Series
    {
        get => (IEnumerable<ChartSeries>?)GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    private static void OnSeriesPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SimpleChart chart) return;
        if (e.NewValue is IEnumerable<ChartSeries> s) chart.SetSeries(s);
        else chart.Clear();
    }

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText), typeof(string), typeof(SimpleChart),
        new PropertyMetadata(string.Empty, (d, _) => ((SimpleChart)d).InvalidateVisual()));

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    /// <summary>Upper bound used on the last render (0..VerticalMax).</summary>
    public double VerticalMax { get; private set; } = 100.0;

    public void SetSeries(IEnumerable<ChartSeries> series)
    {
        _series.Clear();
        if (series is not null)
            _series.AddRange(series);

        int newCount = 0;
        foreach (var s in _series)
            if (s?.Values is not null && s.Values.Count > newCount) newCount = s.Values.Count;

        // While scrolled back, keep the viewport anchored on the same points as new data arrives.
        if (_shift > 0 && newCount > _count) _shift += newCount - _count;
        _count = newCount;
        ClampShift();
        InvalidateVisual();
    }

    public void Clear()
    {
        _series.Clear();
        _count = 0;
        _shift = 0;
        InvalidateVisual();
    }

    private int MaxShift()
    {
        int window = Math.Min(_count, WindowPoints);
        return Math.Max(0, _count - window);
    }

    private void ClampShift()
    {
        int max = MaxShift();
        if (_shift < 0) _shift = 0;
        if (_shift > max) _shift = max;
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (MaxShift() <= 0) return;
        int window = Math.Min(_count, WindowPoints);
        int step = Math.Max(1, window / 10);
        _shift += Math.Sign(e.Delta) * step;
        ClampShift();
        InvalidateVisual();
        e.Handled = true;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (MaxShift() <= 0) return;
        _dragging = true;
        _dragX0 = e.GetPosition(this).X;
        _dragShift0 = _shift;
        CaptureMouse();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        if (_plotRect.Width <= 1) return;
        int window = Math.Min(_count, WindowPoints);
        double dx = e.GetPosition(this).X - _dragX0;
        // dragging right moves the window into the past (increases shift)
        _shift = _dragShift0 + (int)(dx * window / _plotRect.Width);
        ClampShift();
        InvalidateVisual();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    private static ScaleKind ResolveScale(ChartSeries s)
    {
        if (s.Kind is SensorKind k)
        {
            switch (k)
            {
                case SensorKind.Load: return ScaleKind.Load;
                case SensorKind.Temperature: return ScaleKind.Temperature;
                case SensorKind.Voltage: return ScaleKind.Voltage;
                case SensorKind.Clock: return ScaleKind.Clock;
                case SensorKind.Fan: return ScaleKind.Fan;
                case SensorKind.Power: return ScaleKind.Power;
            }
        }

        var unit = NormalizeUnit(s.Unit);
        if (unit.Length == 0) unit = ExtractUnitFromName(s.Name);
        switch (unit)
        {
            case "%": return ScaleKind.Load;
            case "°c": return ScaleKind.Temperature;
            case "v":
            case "в": return ScaleKind.Voltage;
            case "mhz":
            case "ghz":
            case "hz": return ScaleKind.Clock;
            case "rpm":
            case "об/мин": return ScaleKind.Fan;
            case "w":
            case "вт": return ScaleKind.Power;
        }

        var name = (s.Name ?? string.Empty).ToLowerInvariant();
        if (name.Contains("темп") || name.Contains("temp") || name.Contains("°c")) return ScaleKind.Temperature;
        if (name.Contains("нагруз") || name.Contains("загруз") || name.Contains("load")) return ScaleKind.Load;
        if (name.Contains("частот") || name.Contains("clock") || name.Contains("mhz")) return ScaleKind.Clock;
        if (name.Contains("вентил") || name.Contains("кулер") || name.Contains("fan") || name.Contains("rpm")) return ScaleKind.Fan;
        if (name.Contains("мощн") || name.Contains("power") || name.Contains("watt")) return ScaleKind.Power;
        if (name.Contains("напряж") || name.Contains("volt")) return ScaleKind.Voltage;
        return ScaleKind.Unknown;
    }

    private static string NormalizeUnit(string? unit)
        => (unit ?? string.Empty).Trim().ToLowerInvariant();

    private static string ExtractUnitFromName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return string.Empty;
        // MonitoringView formats series as "Hardware · Name (Unit)".
        int end = name.LastIndexOf(')');
        if (end < 0 || end != name.Length - 1) return string.Empty;
        int start = name.LastIndexOf('(', end);
        if (start < 0 || end - start - 1 <= 0) return string.Empty;
        return NormalizeUnit(name.Substring(start + 1, end - start - 1));
    }

    private static double NiceCeiling(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0) return 1.0;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)));
        double fraction = value / magnitude;
        double nice;
        if (fraction <= 1.0) nice = 1.0;
        else if (fraction <= 2.0) nice = 2.0;
        else if (fraction <= 2.5) nice = 2.5;
        else if (fraction <= 5.0) nice = 5.0;
        else nice = 10.0;
        return nice * magnitude;
    }

    private static double SeriesMax(ChartSeries s)
    {
        double max = 0;
        foreach (var v in s.Values)
        {
            if (!double.IsNaN(v) && !double.IsInfinity(v) && v > max) max = v;
        }
        return max;
    }

    private static AxisTicks ComputeVerticalAxis(IReadOnlyList<ChartSeries> series)
    {
        bool hasData = false;
        bool first = true;
        bool zeroBased = false;
        double min = double.MaxValue, max = double.MinValue;

        foreach (var s in series)
        {
            if (s?.Values is null || s.Values.Count == 0) continue;
            if (first)
            {
                zeroBased = ResolveScale(s) == ScaleKind.Load;
                first = false;
            }
            foreach (var v in s.Values)
            {
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                hasData = true;
                if (v < min) min = v;
                if (v > max) max = v;
            }
        }

        // Empty chart/series keeps the legacy 0..100 scale.
        if (!hasData) return ChartAxis.ComputeZeroBased();
        return zeroBased ? ChartAxis.ComputeZeroBased() : ChartAxis.ComputeAuto(min, max);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 30 || double.IsNaN(w) || double.IsNaN(h)) return;

        double ppd = 1.0;
        try { ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { }

        var bg = new SolidColorBrush(Color.FromRgb(0x1D, 0x22, 0x2B));
        var border = new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x3D));
        var gridBrush = new SolidColorBrush(Color.FromRgb(0x24, 0x2B, 0x36));
        var textBrush = new SolidColorBrush(Color.FromRgb(0x8B, 0x95, 0xA7));

        dc.DrawRoundedRectangle(bg, new Pen(border, 1), new Rect(0, 0, w, h), 10, 10);

        // Left margin: y-numbers + vertical axis title; bottom: time labels (+ scroll indicator).
        const double left = 58, top = 26, right = 14, bottom = 20;
        var plot = new Rect(left, top, Math.Max(1, w - left - right), Math.Max(1, h - top - bottom));
        _plotRect = plot;

        var typeface = new Typeface("Segoe UI");

        bool hasData = _series.Any(s => s.Values.Count > 1);
        bool mixed = MixedScales(_series);
        double yMin = 0, yMax = 1, ySpan = 1;
        AxisTicks? axis = null;
        if (mixed)
        {
            foreach (var s in _series) s.Scale = SeriesScale(s);
            VerticalMax = 1.0;
        }
        else
        {
            axis = ComputeVerticalAxis(_series);
            yMin = axis.Value.Min;
            yMax = axis.Value.Max;
            ySpan = yMax > yMin ? yMax - yMin : 1.0;
            VerticalMax = yMax;
        }

        // legend (top, wraps to a second row if needed); "Name value unit"
        var legend = new List<(FormattedText Text, double X, double Y, Color Color)>();
        {
            double lx = plot.Left;
            double rowStart = plot.Left, rowRight = w - 6;
            int row = 0;
            foreach (var s in _series)
            {
                string label = string.IsNullOrEmpty(s.Name) ? "—" : s.Name;
                if (s.Values.Count > 0)
                {
                    double last = s.Values[s.Values.Count - 1];
                    if (!double.IsNaN(last) && !double.IsInfinity(last))
                        label += " " + last.ToString("0.#", CultureInfo.CurrentCulture) + (s.Unit ?? string.Empty);
                }
                var ft = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 11, textBrush, ppd);
                if (lx > rowStart && lx + 13 + ft.Width + 16 > rowRight)
                {
                    row++;
                    lx = rowStart;
                }
                legend.Add((ft, lx, 13 + row * 15, s.Color));
                lx += 13 + ft.Width + 16;
            }
            if (row > 0)
            {
                double shift = row * 15;
                plot = new Rect(plot.Left, plot.Top + shift, plot.Width, Math.Max(1, plot.Height - shift));
                _plotRect = plot;
            }
        }

        // horizontal grid + y labels
        var gridPen = new Pen(gridBrush, 1);
        if (mixed)
        {
            for (int i = 0; i <= 4; i++)
            {
                double y = plot.Top + plot.Height * i / 4.0;
                dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                string txt = ((4 - i) * 25.0).ToString("0", CultureInfo.InvariantCulture) + "%";
                var ft = new FormattedText(
                    txt, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, textBrush, ppd);
                dc.DrawText(ft, new Point(plot.Left - ft.Width - 6, y - ft.Height / 2));
            }
        }
        else if (axis is { } a)
        {
            foreach (double tick in a.Ticks)
            {
                double f = (tick - yMin) / ySpan;
                if (f < -1e-9 || f > 1.0 + 1e-9) continue;
                double y = plot.Bottom - plot.Height * Math.Clamp(f, 0, 1);
                dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                string txt = ChartAxis.FormatTick(tick, a.Step);
                var ft = new FormattedText(
                    txt, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, textBrush, ppd);
                dc.DrawText(ft, new Point(plot.Left - ft.Width - 6, y - ft.Height / 2));
            }
        }

        // vertical border lines
        dc.DrawLine(gridPen, new Point(plot.Left, plot.Top), new Point(plot.Left, plot.Bottom));
        dc.DrawLine(gridPen, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));

        // Y axis title: sensor name (and unit) rotated -90°, along the left side
        {
            string yTitle = _series.Count == 1
                ? Shorten(_series[0].Name, 30)
                : (_series.Count > 1 ? "Значения" : string.Empty);
            if (!string.IsNullOrWhiteSpace(yTitle))
            {
                var ftT = new FormattedText(yTitle, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    typeface, 10, textBrush, ppd);
                double cx = 12;
                double cy = plot.Top + plot.Height / 2 + ftT.Width / 2;
                dc.PushTransform(new RotateTransform(-90, cx, cy));
                dc.DrawText(ftT, new Point(cx, cy));
                dc.Pop();
            }
        }

        // legend dots + text
        foreach (var (text, x0, y0, color) in legend)
        {
            var dot = new SolidColorBrush(color);
            dc.DrawEllipse(dot, null, new Point(x0 + 4, y0), 4, 4);
            dc.DrawText(text, new Point(x0 + 13, y0 - text.Height / 2));
        }

        if (!hasData)
        {
            var empty = new FormattedText(
                string.IsNullOrEmpty(EmptyText) ? "—" : EmptyText,
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 12, textBrush, ppd);
            dc.DrawText(empty, new Point(plot.Left + (plot.Width - empty.Width) / 2,
                                         plot.Top + (plot.Height - empty.Height) / 2));
            return;
        }

        // visible window [start..end)
        int window = Math.Min(_count, WindowPoints);
        int maxShift = Math.Max(0, _count - window);
        if (_shift > maxShift) _shift = maxShift;
        if (_shift < 0) _shift = 0;
        int end = _count - _shift;
        int start = Math.Max(0, end - window);
        if (end <= start) end = Math.Min(_count, start + 1);
        double span = Math.Max(1, end - start - 1);

        // X axis: real-time positions when timestamps are present, otherwise index-based.
        var times = _series.Select(s => s.Times).FirstOrDefault(t => t is not null && t.Count > 1);
        bool timeMode = false;
        DateTime t0 = default, tEnd = default;
        if (times is not null && start >= 0 && end - 1 < times.Count)
        {
            t0 = times[start];
            tEnd = times[end - 1];
            timeMode = tEnd > t0;
        }
        bool withDate = timeMode && times is not null &&
                        ChartAxis.NeedsDate(times[0], times[times.Count - 1]);
        {
            var now = DateTime.Now;
            int labels = plot.Width < 260 ? 3 : 4;
            if (timeMode)
            {
                foreach (var tickTime in ChartAxis.TimeTicks(t0, tEnd, labels))
                {
                    var ft = new FormattedText(ChartAxis.FormatTime(tickTime, withDate),
                        CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 9, textBrush, ppd);
                    double x = plot.Left + plot.Width * ChartAxis.MapTime(tickTime, t0, tEnd);
                    x = Math.Clamp(x - ft.Width / 2, plot.Left - 2, plot.Right - ft.Width + 2);
                    dc.DrawText(ft, new Point(x, plot.Bottom + 2));
                }
            }
            else
            {
                for (int k = 0; k < labels; k++)
                {
                    int idx = start + (int)Math.Round(k * (end - 1 - start) / (double)(labels - 1));
                    if (idx < 0) idx = 0;
                    DateTime t = times is not null && idx < times.Count
                        ? times[idx]
                        : now.AddSeconds(idx - (_count - 1));
                    var ft = new FormattedText(ChartAxis.FormatTime(t, withDate),
                        CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 9, textBrush, ppd);
                    double x = plot.Left + plot.Width * (idx - start) / span;
                    x = Math.Clamp(x - ft.Width / 2, plot.Left - 2, plot.Right - ft.Width + 2);
                    dc.DrawText(ft, new Point(x, plot.Bottom + 2));
                }
            }
        }

        foreach (var s in _series)
        {
            var vals = s.Values;
            if (vals.Count < 2) continue;

            int sEnd = Math.Min(end, vals.Count);
            int sStart = Math.Min(start, sEnd);
            if (sEnd - sStart < 2) continue;

            bool seriesTimes = timeMode && s.Times is not null && s.Times.Count >= sEnd;
            double denom = mixed ? (s.Scale > 0 ? s.Scale : 1.0) : ySpan;
            double yBase = mixed ? 0.0 : yMin;

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                bool started = false;
                for (int i = sStart; i < sEnd; i++)
                {
                    double v = vals[i];
                    if (double.IsNaN(v) || double.IsInfinity(v)) v = 0;
                    double x = seriesTimes
                        ? plot.Left + plot.Width * ChartAxis.MapTime(s.Times![i], t0, tEnd)
                        : plot.Left + plot.Width * (i - start) / span;
                    double y = plot.Bottom - plot.Height * Math.Clamp((v - yBase) / denom, 0, 1);
                    var p = new Point(x, y);
                    if (!started)
                    {
                        ctx.BeginFigure(p, false, false);
                        started = true;
                    }
                    else
                    {
                        ctx.LineTo(p, true, true);
                    }
                }
            }
            geo.Freeze();
            var pen = new Pen(new SolidColorBrush(s.Color), 1.8)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            dc.DrawGeometry(null, pen, geo);
        }

        // scroll indicator (only when the history is longer than the window)
        if (maxShift > 0)
        {
            double trackW = plot.Width;
            double frac = window / (double)_count;
            double thumbW = Math.Max(18, trackW * frac);
            double pos = maxShift > 0 ? (double)(maxShift - _shift) / maxShift : 1.0; // 0 = oldest .. 1 = newest
            double tx = plot.Left + (trackW - thumbW) * pos;
            double ty = plot.Bottom - 4;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x24, 0x2B, 0x36)), null,
                new Rect(plot.Left, ty, trackW, 3), 1.5, 1.5);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x4F, 0x8C, 0xFF)), null,
                new Rect(tx, ty, thumbW, 3), 1.5, 1.5);
        }
    }

    private static string Shorten(string? text, int max)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= max) return text ?? string.Empty;
        return text.Substring(0, Math.Max(1, max - 1)).TrimEnd() + "…";
    }

    private static bool MixedScales(IReadOnlyList<ChartSeries> series)
    {
        if (series.Count < 2) return false;
        ScaleKind? first = null;
        foreach (var s in series)
        {
            if (s is null) continue;
            var k = ResolveScale(s);
            if (first is null) { first = k; continue; }
            if (first != k) return true;
        }
        return false;
    }

    private static double SeriesScale(ChartSeries s)
    {
        double max = SeriesMax(s);
        double bound = ResolveScale(s) switch
        {
            ScaleKind.Load => 100.0,
            ScaleKind.Temperature => Math.Max(100.0, Math.Ceiling(max + 10.0)),
            ScaleKind.Voltage => NiceCeiling(max * 1.5),
            ScaleKind.Clock or ScaleKind.Fan or ScaleKind.Power => NiceCeiling(max * 1.25),
            _ => Math.Max(100.0, NiceCeiling(max * 1.25))
        };
        if (bound <= 0 || double.IsNaN(bound) || double.IsInfinity(bound)) bound = 100.0;
        return bound;
    }
}
