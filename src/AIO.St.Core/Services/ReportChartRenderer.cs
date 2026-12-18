using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

/// <summary>
/// Renders report charts as PNG images (pure managed, no external drawing libs):
/// <list type="bullet">
/// <item>temperature line chart (CPU / GPU) from stress-test <c>Samples</c>;</item>
/// <item>benchmark bar chart from <c>Benchmarks</c> (Name / Score / Unit).</item>
/// </list>
/// Returns <c>null</c> when there is no data so callers can skip the block.
/// </summary>
public static class ReportChartRenderer
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly ChartCanvas.Rgb Accent = ChartCanvas.Rgb.FromHex("#4F8CFF");
    private static readonly ChartCanvas.Rgb CpuColor = ChartCanvas.Rgb.FromHex("#2563EB");
    private static readonly ChartCanvas.Rgb GpuColor = ChartCanvas.Rgb.FromHex("#EA580C");
    private static readonly ChartCanvas.Rgb GridColor = ChartCanvas.Rgb.FromHex("#E3E8F0");
    private static readonly ChartCanvas.Rgb AxisColor = ChartCanvas.Rgb.FromHex("#9AA3B2");
    private static readonly ChartCanvas.Rgb TextColor = ChartCanvas.Rgb.FromHex("#4B5563");
    private static readonly ChartCanvas.Rgb TitleColor = ChartCanvas.Rgb.FromHex("#1F2430");
    private static readonly ChartCanvas.Rgb BarTrack = ChartCanvas.Rgb.FromHex("#EEF2F8");

    // ------------------------------------------------------------------ temperature chart

    /// <summary>
    /// Builds a CPU/GPU temperature line chart from stress-test samples.
    /// Returns PNG bytes, or <c>null</c> when no sample has a temperature &gt; 0.
    /// </summary>
    public static byte[]? TryRenderTemperatureChart(ReportData? data)
    {
        if (data?.Stress == null) return null;

        List<double> seconds = new();
        List<double> cpu = new();
        List<double> gpu = new();

        foreach (var stress in data.Stress)
        {
            if (stress == null) continue;
            var samplesObj = GetMember(stress, "Samples");
            if (samplesObj is not IEnumerable samples) continue;

            List<double> sSec = new();
            List<double> sCpu = new();
            List<double> sGpu = new();
            int index = 0;

            foreach (var sample in samples)
            {
                if (sample == null) continue;
                double t = ToDouble(GetMember(sample, "Seconds"));
                if (t <= 0) t = index;
                index++;

                double ct = ToDouble(GetMember(sample, "CpuTempC"));
                double gt = ToDouble(GetMember(sample, "GpuTempC"));

                sSec.Add(t);
                sCpu.Add(ct > 0 && ct < 150 ? ct : double.NaN);
                sGpu.Add(gt > 0 && gt < 150 ? gt : double.NaN);
            }

            bool hasAny = sCpu.Any(v => !double.IsNaN(v)) || sGpu.Any(v => !double.IsNaN(v));
            if (hasAny)
            {
                seconds = sSec;
                cpu = sCpu;
                gpu = sGpu;
                break; // first stress result with temperature samples
            }
        }

        if (seconds.Count < 2) return null;

        bool hasCpu = cpu.Any(v => !double.IsNaN(v));
        bool hasGpu = gpu.Any(v => !double.IsNaN(v));
        if (!hasCpu && !hasGpu) return null;

        var values = new List<double>();
        if (hasCpu) values.AddRange(cpu.Where(v => !double.IsNaN(v)));
        if (hasGpu) values.AddRange(gpu.Where(v => !double.IsNaN(v)));
        if (values.Count == 0) return null;

        double minV = Math.Floor(values.Min() - 2);
        double maxV = Math.Ceiling(values.Max() + 2);
        if (maxV - minV < 4) maxV = minV + 4;

        double tMin = seconds.Min();
        double tMax = seconds.Max();
        if (tMax - tMin <= 0) tMax = tMin + 1;

        const int W = 900;
        const int H = 300;
        const double left = 58, right = 18, top = 34, bottom = 34;
        double plotW = W - left - right;
        double plotH = H - top - bottom;

        var canvas = new ChartCanvas(W, H);

        // Plot background
        canvas.FillRect(left, top, plotW, plotH, ChartCanvas.Rgb.FromHex("#FBFCFE"));

        // Horizontal grid + Y labels (5 steps)
        const int ySteps = 4;
        for (int i = 0; i <= ySteps; i++)
        {
            double v = minV + (maxV - minV) * i / ySteps;
            double y = top + plotH - plotH * i / ySteps;
            canvas.DrawLine(left, y, left + plotW, y, 1, GridColor);
            canvas.DrawText(left - 8, y - 7, Math.Round(v, 1).ToString("0.#", Inv), 2, TextColor, alignRight: true);
        }

        // Vertical grid + X labels (5 steps)
        const int xSteps = 4;
        for (int i = 0; i <= xSteps; i++)
        {
            double v = tMin + (tMax - tMin) * i / xSteps;
            double x = left + plotW * i / xSteps;
            canvas.DrawLine(x, top, x, top + plotH, 1, GridColor);
            string label = v.ToString("0.#", Inv) + "s";
            canvas.DrawText(x, top + plotH + 8, label, 2, TextColor,
                alignRight: i == xSteps);
        }

        // Axes
        canvas.DrawLine(left, top, left, top + plotH, 1.5, AxisColor);
        canvas.DrawLine(left, top + plotH, left + plotW, top + plotH, 1.5, AxisColor);

        // Title + legend
        canvas.DrawText(left, 8, "°C", 2, TitleColor);
        double legendX = left + 70;
        if (hasCpu)
        {
            canvas.DrawLine(legendX, 16, legendX + 26, 16, 3, CpuColor);
            canvas.DrawText(legendX + 32, 8, "CPU", 2, TitleColor);
            legendX += 110;
        }
        if (hasGpu)
        {
            canvas.DrawLine(legendX, 16, legendX + 26, 16, 3, GpuColor);
            canvas.DrawText(legendX + 32, 8, "GPU", 2, TitleColor);
        }

        double X(double t) => left + (t - tMin) / (tMax - tMin) * plotW;
        double Y(double v) => top + plotH - (v - minV) / (maxV - minV) * plotH;

        void DrawSeries(List<double> series, ChartCanvas.Rgb color)
        {
            var points = new List<(double X, double Y)>();
            for (int i = 0; i < series.Count; i++)
            {
                double v = series[i];
                if (double.IsNaN(v)) continue;
                points.Add((X(seconds[i]), Y(v)));
            }

            if (points.Count >= 2)
            {
                canvas.DrawPolyline(points, 2.4, color);
            }
            else if (points.Count == 1)
            {
                canvas.DrawCircle(points[0].X, points[0].Y, 3, color);
            }
        }

        if (hasCpu) DrawSeries(cpu, CpuColor);
        if (hasGpu) DrawSeries(gpu, GpuColor);

        // Outline the plot area
        canvas.DrawLine(left, top, left + plotW, top, 1, AxisColor);
        canvas.DrawLine(left + plotW, top, left + plotW, top + plotH, 1, AxisColor);

        return canvas.ToPng();
    }

    // ------------------------------------------------------------------ benchmark chart

    /// <summary>
    /// Builds a horizontal bar chart from benchmark results.
    /// Returns PNG bytes, or <c>null</c> when there are no scored benchmarks.
    /// </summary>
    public static byte[]? TryRenderBenchmarkChart(ReportData? data)
    {
        var bars = ExtractBenchmarks(data?.Benchmarks);
        if (bars.Count == 0) return null;

        const int maxBars = 10;
        if (bars.Count > maxBars)
        {
            bars = bars.OrderByDescending(b => b.Score).Take(maxBars).ToList();
        }

        double maxScore = bars.Max(b => b.Score);
        if (maxScore <= 0) return null;

        const int W = 900;
        const int rowH = 34;
        const int top = 14;
        const int bottom = 12;
        int H = top + bottom + bars.Count * rowH;

        const double left = 44;
        const double right = 150;
        double barAreaW = W - left - right;

        var canvas = new ChartCanvas(W, H);

        for (int i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            double y = top + i * rowH;
            double barH = 20;
            double barY = y + (rowH - barH) / 2;

            // Index label
            canvas.DrawText(8, barY + 3, (i + 1).ToString(Inv), 2, TextColor);

            // Track + bar
            canvas.FillRect(left, barY, barAreaW, barH, BarTrack);
            double barW = Math.Max(3, barAreaW * (bar.Score / maxScore));
            canvas.FillRect(left, barY, barW, barH, Accent);

            // Score value right of bar (inside track area, right aligned before the right column)
            string value = FormatScore(bar.Score) + SanitizeUnit(bar.Unit);
            canvas.DrawText(left + barAreaW + 10, barY + 3, value, 2, TitleColor);
        }

        return canvas.ToPng();
    }

    /// <summary>Extracted benchmark rows (also used by the PDF legend table).</summary>
    public static List<(string Name, double Score, string Unit)> ExtractBenchmarks(IEnumerable<object>? benchmarks)
    {
        var result = new List<(string Name, double Score, string Unit)>();
        if (benchmarks == null) return result;

        foreach (var item in benchmarks)
        {
            if (item == null) continue;
            if (item is string s)
            {
                // Plain string is not a benchmark score — skip.
                _ = s;
                continue;
            }

            double score = ToDouble(GetMember(item, "Score", "Value", "Result"));
            if (double.IsNaN(score) || double.IsInfinity(score) || score <= 0) continue;

            string name = (GetMember(item, "Name", "Title") as string ?? "").Trim();
            if (name.Length == 0) name = "Benchmark " + (result.Count + 1).ToString(Inv);
            string unit = (GetMember(item, "Unit") as string ?? "").Trim();

            result.Add((name, score, unit));
        }

        return result;
    }

    private static string SanitizeUnit(string unit)
    {
        if (string.IsNullOrWhiteSpace(unit)) return "";
        // The bitmap font is ASCII-only; skip units that cannot be rendered cleanly.
        foreach (char c in unit)
        {
            if (c < 32 || c > 126) return "";
        }
        return " " + unit;
    }

    private static string FormatScore(double score)
    {
        if (Math.Abs(score) >= 1000)
        {
            return score.ToString("0", Inv);
        }
        return Math.Round(score, 1).ToString("0.#", Inv);
    }

    // ------------------------------------------------------------------ reflection helpers

    private static object? GetMember(object? obj, params string[] names)
    {
        if (obj == null) return null;
        try
        {
            var t = obj.GetType();
            if (obj is string || t.IsPrimitive) return obj;

            foreach (var name in names)
            {
                try
                {
                    var f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (f != null) return f.GetValue(obj);
                }
                catch { }

                try
                {
                    var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (p != null && p.CanRead && p.GetIndexParameters().Length == 0) return p.GetValue(obj);
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    private static double ToDouble(object? v)
    {
        if (v == null) return 0;
        try
        {
            if (v is double d) return d;
            if (v is float f) return f;
            if (v is decimal m) return (double)m;
            if (v is int i) return i;
            if (v is long l) return l;
            if (v is bool b) return b ? 1 : 0;
            if (v is Enum) return Convert.ToDouble(Convert.ToInt32(v), Inv);
            return Convert.ToDouble(v, Inv);
        }
        catch
        {
            return 0;
        }
    }
}
