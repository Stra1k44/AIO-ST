using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace AIO.St.App.Controls;

public sealed class ChartSeries
{
    public string Name { get; set; } = string.Empty;
    public Color Color { get; set; } = Color.FromRgb(0x4F, 0x8C, 0xFF);
    public List<double> Values { get; set; } = new();
}

/// <summary>
/// Lightweight line chart rendered directly with DrawingContext (no third-party libs).
/// Multiple series share one axis; 0..max is auto-scaled (minimum upper bound 100).
/// </summary>
public sealed class SimpleChart : FrameworkElement
{
    private readonly List<ChartSeries> _series = new();

    public string EmptyText { get; set; } = string.Empty;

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
        double maxVal = 100.0;
        foreach (var s in _series)
        {
            foreach (var v in s.Values)
            {
                if (!double.IsNaN(v) && !double.IsInfinity(v) && v > maxVal) maxVal = v;
            }
        }
        // round up to a nice step
        maxVal = Math.Ceiling(maxVal / 25.0) * 25.0;
        if (maxVal <= 0) maxVal = 100;

        // horizontal grid + y labels
        var gridPen = new Pen(gridBrush, 1);
        for (int i = 0; i <= 4; i++)
        {
            double y = plot.Top + plot.Height * i / 4.0;
            dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            double val = maxVal * (4 - i) / 4.0;
            var ft = new FormattedText(
                val.ToString("0", CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, textBrush, ppd);
            dc.DrawText(ft, new Point(plot.Left - ft.Width - 6, y - ft.Height / 2));
        }

        // vertical border lines
        dc.DrawLine(gridPen, new Point(plot.Left, plot.Top), new Point(plot.Left, plot.Bottom));
        dc.DrawLine(gridPen, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));

        // legend (top-left inside card)
        double lx = plot.Left;
        double ly = 13;
        foreach (var s in _series)
        {
            var dot = new SolidColorBrush(s.Color);
            dc.DrawEllipse(dot, null, new Point(lx + 4, ly), 4, 4);
            var name = new FormattedText(
                string.IsNullOrEmpty(s.Name) ? "—" : s.Name,
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 11, textBrush, ppd);
            dc.DrawText(name, new Point(lx + 13, ly - name.Height / 2));
            lx += 13 + name.Width + 16;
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
            int count = (vals.Count + stride - 1) / stride;

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                bool started = false;
                for (int i = 0; i < vals.Count; i += stride)
                {
                    double v = vals[i];
                    if (double.IsNaN(v) || double.IsInfinity(v)) v = 0;
                    double x = plot.Left + plot.Width * (i / (double)Math.Max(1, vals.Count - 1));
                    double y = plot.Bottom - plot.Height * Math.Clamp(v / maxVal, 0, 1);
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
}
