using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AIO.St.Core.Models;

namespace AIO.St.App.Controls;

public sealed class ChartSeries
{
    public string Name { get; set; } = string.Empty;
    public Color Color { get; set; } = Color.FromRgb(0x4F, 0x8C, 0xFF);
    public List<double> Values { get; set; } = new();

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
/// </summary>
public sealed class SimpleChart : FrameworkElement
{
    private enum ScaleKind { Unknown, Load, Temperature, Voltage, Clock, Fan, Power }

    private readonly List<ChartSeries> _series = new();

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
        InvalidateVisual();
    }

    public void Clear()
    {
        _series.Clear();
        InvalidateVisual();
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

    private static double ComputeUpperBound(IReadOnlyList<ChartSeries> series)
    {
        double best = 0;
        bool hasData = false;

        foreach (var s in series)
        {
            if (s?.Values is null || s.Values.Count == 0) continue;

            double max = SeriesMax(s);
            hasData = true;
            double bound = ResolveScale(s) switch
            {
                ScaleKind.Load => 100.0,
                ScaleKind.Temperature => Math.Max(100.0, Math.Ceiling(max + 10.0)),
                ScaleKind.Voltage => NiceCeiling(max * 1.5),
                ScaleKind.Clock or ScaleKind.Fan or ScaleKind.Power => NiceCeiling(max * 1.25),
                _ => Math.Max(100.0, NiceCeiling(max * 1.25))
            };
            if (bound <= 0 || double.IsNaN(bound) || double.IsInfinity(bound)) bound = 100.0;
            if (bound > best) best = bound;
        }

        // Empty chart/series keeps the legacy 0..100 scale.
        return hasData && best > 0 ? best : 100.0;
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

        var plot = new Rect(46, 26, Math.Max(1, w - 46 - 14), Math.Max(1, h - 26 - 24));

        var typeface = new Typeface("Segoe UI");

        bool hasData = _series.Any(s => s.Values.Count > 1);
        bool mixed = MixedScales(_series);
        double maxVal;
        if (mixed)
        {
            foreach (var s in _series) s.Scale = SeriesScale(s);
            maxVal = 1.0;
        }
        else
        {
            maxVal = ComputeUpperBound(_series);
        }
        VerticalMax = maxVal;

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
            }
        }

        // horizontal grid + y labels
        var gridPen = new Pen(gridBrush, 1);
        string labelFormat = maxVal <= 20 ? "0.##" : "0";
        for (int i = 0; i <= 4; i++)
        {
            double y = plot.Top + plot.Height * i / 4.0;
            dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            double val = maxVal * (4 - i) / 4.0;
            string txt = mixed
                ? (val * 100.0).ToString("0", CultureInfo.InvariantCulture) + "%"
                : val.ToString(labelFormat, CultureInfo.InvariantCulture);
            var ft = new FormattedText(
                txt, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, textBrush, ppd);
            dc.DrawText(ft, new Point(plot.Left - ft.Width - 6, y - ft.Height / 2));
        }

        // vertical border lines
        dc.DrawLine(gridPen, new Point(plot.Left, plot.Top), new Point(plot.Left, plot.Bottom));
        dc.DrawLine(gridPen, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));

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

        foreach (var s in _series)
        {
            var vals = s.Values;
            if (vals.Count < 2) continue;

            int maxPoints = Math.Max(2, (int)plot.Width); // down-sample for very long series
            int stride = Math.Max(1, vals.Count / maxPoints);
            double denom = mixed ? (s.Scale > 0 ? s.Scale : 1.0) : maxVal;

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                bool started = false;
                for (int i = 0; i < vals.Count; i += stride)
                {
                    double v = vals[i];
                    if (double.IsNaN(v) || double.IsInfinity(v)) v = 0;
                    double x = plot.Left + plot.Width * (i / (double)Math.Max(1, vals.Count - 1));
                    double y = plot.Bottom - plot.Height * Math.Clamp(v / denom, 0, 1);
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
