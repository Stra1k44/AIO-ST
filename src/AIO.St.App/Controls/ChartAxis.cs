using System.Globalization;

namespace AIO.St.App.Controls;

/// <summary>Vertical axis domain and tick values (pure data, no WPF).</summary>
public readonly record struct AxisTicks(double Min, double Max, double Step, IReadOnlyList<double> Ticks);

/// <summary>
/// Pure chart geometry helpers: vertical auto-scaling with "nice" ticks and
/// real-time horizontal mapping / tick selection. Kept free of WPF so it can be unit-tested.
/// </summary>
public static class ChartAxis
{
    /// <summary>Target number of vertical divisions (3..5 ticks between min and max).</summary>
    public const int DefaultDivisions = 4;

    /// <summary>
    /// Fixed 0..100 axis (percent-like series / Health Score) with nice ticks.
    /// </summary>
    public static AxisTicks ComputeZeroBased()
    {
        // 0, 25, 50, 75, 100 — 4 divisions, 5 ticks.
        return new AxisTicks(0.0, 100.0, 25.0, new[] { 0.0, 25.0, 50.0, 75.0, 100.0 });
    }

    /// <summary>
    /// Auto-scales the vertical axis to [dataMin..dataMax].
    /// Adds padding (~10% of range), widens flat series around the center (±5% of value)
    /// and rounds the domain to a 1-2-5 * 10^n step with 3..5 divisions.
    /// </summary>
    public static AxisTicks ComputeAuto(double dataMin, double dataMax, int targetDivisions = DefaultDivisions)
    {
        if (targetDivisions < 2) targetDivisions = 2;

        if (!IsFinite(dataMin) || !IsFinite(dataMax))
            return ComputeZeroBased();

        if (dataMax < dataMin) (dataMin, dataMax) = (dataMax, dataMin);

        double range = dataMax - dataMin;
        double magnitude = Math.Max(Math.Abs(dataMin), Math.Abs(dataMax));

        // Flat data (or variation below 2% of the value): zoom in around the center so
        // tiny changes remain visible instead of collapsing into a straight line.
        double lo, hi;
        if (range <= 0 || range < 0.02 * magnitude)
        {
            double center = (dataMin + dataMax) / 2.0;
            double half = magnitude > 0 ? magnitude * 0.05 : 0.5;
            if (half <= 0 || !IsFinite(half)) half = 0.5;
            lo = center - half;
            hi = center + half;
        }
        else
        {
            double pad = range * 0.1;
            lo = dataMin - pad;
            hi = dataMax + pad;
        }

        // Do not show negative territory for strictly non-negative data.
        if (dataMin >= 0 && lo < 0) lo = 0;

        if (hi <= lo)
        {
            double pad = Math.Max(Math.Abs(hi) * 0.05, 0.5);
            lo = Math.Min(lo, hi - pad);
            hi = lo + 2 * pad;
        }

        return BuildNiceTicks(lo, hi, targetDivisions);
    }

    /// <summary>Rounds [lo..hi] outward to a 1-2-5 * 10^n step with 3..5 divisions.</summary>
    public static AxisTicks BuildNiceTicks(double lo, double hi, int targetDivisions = DefaultDivisions)
    {
        if (!IsFinite(lo) || !IsFinite(hi)) return ComputeZeroBased();
        if (hi <= lo) hi = lo + Math.Max(Math.Abs(lo) * 0.05, 0.5);

        double span = hi - lo;
        int exp = (int)Math.Floor(Math.Log10(span));

        AxisTicks? best = null;
        double bestScore = double.MaxValue;

        for (int e = exp - 1; e <= exp + 1; e++)
        {
            double baseMag = Math.Pow(10, e);
            foreach (double m in new[] { 1.0, 2.0, 5.0 })
            {
                double step = m * baseMag;
                if (!IsFinite(step) || step <= 0) continue;

                double nLo = Math.Floor(lo / step + 1e-9) * step;
                double nHi = Math.Ceiling(hi / step - 1e-9) * step;
                int divisions = (int)Math.Round((nHi - nLo) / step);
                if (divisions < 1) continue;

                // Prefer 3..5 divisions (4 ticks between bounds + bounds), then closeness to target.
                double score;
                if (divisions >= 3 && divisions <= 5) score = Math.Abs(divisions - targetDivisions);
                else score = 100 + Math.Min(Math.Abs(divisions - 3), Math.Abs(divisions - 5)) * 10
                             + Math.Abs(divisions - targetDivisions) * 0.01;

                if (score < bestScore)
                {
                    double decimals = Math.Max(0, -e + (m == 5 ? 0 : 1) + 2);
                    var ticks = new List<double>(divisions + 1);
                    for (int i = 0; i <= divisions; i++)
                        ticks.Add(Math.Round(nLo + i * step, Math.Min(10, (int)decimals)));
                    best = new AxisTicks(nLo, nHi, step, ticks);
                    bestScore = score;
                }
            }
        }

        return best ?? ComputeZeroBased();
    }

    /// <summary>1-2-5 * 10^n "nice" step not smaller than <paramref name="raw"/>.</summary>
    public static double NiceStep(double raw)
    {
        if (!IsFinite(raw) || raw <= 0) return 1.0;
        double exp = Math.Floor(Math.Log10(raw));
        double mag = Math.Pow(10, exp);
        double frac = raw / mag;
        double nice = frac <= 1.0 ? 1.0 : frac <= 2.0 ? 2.0 : frac <= 5.0 ? 5.0 : 10.0;
        return nice * mag;
    }

    /// <summary>Number of decimals needed to render ticks with the given step.</summary>
    public static int TickDecimals(double step)
    {
        if (!IsFinite(step) || step <= 0) return 0;
        int d = (int)Math.Ceiling(-Math.Log10(step) - 1e-9);
        return Math.Clamp(d, 0, 6);
    }

    /// <summary>Formats a vertical tick label (e.g. "12.5", "40", "0.05").</summary>
    public static string FormatTick(double value, double step)
    {
        int decimals = TickDecimals(step);
        if (decimals <= 0)
            return Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
        string fmt = "0." + new string('#', decimals);
        return value.ToString(fmt, CultureInfo.InvariantCulture);
    }

    /// <summary>Maps a timestamp into the 0..1 horizontal position of [t0..tEnd].</summary>
    public static double MapTime(DateTime t, DateTime t0, DateTime tEnd)
    {
        long span = (tEnd - t0).Ticks;
        if (span <= 0) return 0.0;
        double f = (t - t0).Ticks / (double)span;
        return Math.Clamp(f, 0.0, 1.0);
    }

    /// <summary>Equal real-time intervals between t0 and tEnd (inclusive).</summary>
    public static IReadOnlyList<DateTime> TimeTicks(DateTime t0, DateTime tEnd, int count)
    {
        if (count < 2 || tEnd <= t0) return new[] { t0 };
        long span = (tEnd - t0).Ticks;
        var ticks = new List<DateTime>(count);
        for (int k = 0; k < count; k++)
        {
            long add = k == count - 1 ? span : (long)Math.Round(span * (k / (double)(count - 1)));
            ticks.Add(t0.AddTicks(add));
        }
        return ticks;
    }

    /// <summary>Use date+time labels when the history spans more than 24 hours or crosses midnight.</summary>
    public static bool NeedsDate(DateTime first, DateTime last)
    {
        if (last < first) (first, last) = (last, first);
        return (last - first) > TimeSpan.FromHours(24) || first.Date != last.Date;
    }

    /// <summary>Formats a horizontal time label: "HH:mm:ss" or "dd.MM HH:mm".</summary>
    public static string FormatTime(DateTime t, bool withDate)
        => t.ToString(withDate ? "dd.MM HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture);

    private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
}
