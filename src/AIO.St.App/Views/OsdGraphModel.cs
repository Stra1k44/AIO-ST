using System.Globalization;

namespace AIO.St.App.Views;

/// <summary>One OSD sensor sample: CPU/GPU temperatures and loads (null = sensor unavailable).</summary>
public readonly record struct OsdSample(
    DateTime Time,
    double? CpuTemp,
    double? CpuLoad,
    double? GpuTemp,
    double? GpuLoad);

/// <summary>A point in graph canvas coordinates (DIP).</summary>
public readonly record struct OsdPoint(double X, double Y);

/// <summary>Computed geometry and labels for one OSD graph redraw.</summary>
public sealed class OsdGraphRender
{
    public bool HasData { get; init; }
    public bool UsingLoad { get; init; }
    public bool HasCpu { get; init; }
    public bool HasGpu { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public string MinLabel { get; init; } = string.Empty;
    public string MaxLabel { get; init; } = string.Empty;
    public IReadOnlyList<OsdPoint> CpuPoints { get; init; } = Array.Empty<OsdPoint>();
    public IReadOnlyList<OsdPoint> GpuPoints { get; init; } = Array.Empty<OsdPoint>();
    public OsdPoint? CpuLast { get; init; }
    public OsdPoint? GpuLast { get; init; }
}

/// <summary>
/// Pure rolling-window model for the OSD mini-graph: stores the last 60 s of samples
/// (at most <see cref="MaxSamples"/>), auto-scales Y and projects series onto the canvas.
/// Kept free of WPF types so it can be unit-tested from the non-WPF test project.
/// </summary>
public sealed class OsdGraphModel
{
    /// <summary>60 s window at the 1.5 s OSD refresh interval.</summary>
    public const int MaxSamples = 40;

    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);

    private readonly List<OsdSample> _samples = new();

    public IReadOnlyList<OsdSample> Samples => _samples;

    /// <summary>Adds a sample and drops everything older than <see cref="Window"/>.</summary>
    public void Add(double? cpuTemp, double? cpuLoad, double? gpuTemp, double? gpuLoad, DateTime? now = null)
    {
        DateTime time = now ?? DateTime.Now;
        _samples.Add(new OsdSample(
            time,
            Sanitize(cpuTemp, 150),
            Sanitize(cpuLoad, 100),
            Sanitize(gpuTemp, 150),
            Sanitize(gpuLoad, 100)));
        Prune(time);
    }

    public void Clear() => _samples.Clear();

    /// <summary>
    /// Builds polyline points for the CPU and GPU series inside the given plot rectangle.
    /// Temperatures are plotted when any temperature exists in the window; otherwise the
    /// model falls back to loads (0–100 %), so a machine without temp sensors still shows data.
    /// </summary>
    public OsdGraphRender Build(DateTime now, double plotLeft, double plotTop, double plotWidth, double plotHeight)
    {
        if (_samples.Count == 0 || plotWidth <= 0 || plotHeight <= 0)
            return new OsdGraphRender { HasData = false };

        Prune(now);

        bool anyTemp = _samples.Any(s => s.CpuTemp.HasValue || s.GpuTemp.HasValue);
        bool useLoad = !anyTemp;

        var values = new List<double>(_samples.Count * 2);
        foreach (var s in _samples)
        {
            double? c = useLoad ? s.CpuLoad : s.CpuTemp;
            double? g = useLoad ? s.GpuLoad : s.GpuTemp;
            if (c.HasValue) values.Add(c.Value);
            if (g.HasValue) values.Add(g.Value);
        }

        if (values.Count == 0)
            return new OsdGraphRender { HasData = false, UsingLoad = useLoad };

        var (lo, hi) = ComputeRange(values, useLoad);

        var cpuPoints = new List<OsdPoint>();
        var gpuPoints = new List<OsdPoint>();
        OsdPoint? cpuLast = null, gpuLast = null;

        foreach (var s in _samples)
        {
            double age = (now - s.Time).TotalSeconds;
            if (age < 0) age = 0;
            if (age > Window.TotalSeconds) continue;
            double x = plotLeft + (1.0 - age / Window.TotalSeconds) * plotWidth;

            double? c = useLoad ? s.CpuLoad : s.CpuTemp;
            if (c.HasValue)
            {
                var p = new OsdPoint(x, MapY(c.Value, lo, hi, plotTop, plotHeight));
                cpuPoints.Add(p);
                cpuLast = p;
            }

            double? g = useLoad ? s.GpuLoad : s.GpuTemp;
            if (g.HasValue)
            {
                var p = new OsdPoint(x, MapY(g.Value, lo, hi, plotTop, plotHeight));
                gpuPoints.Add(p);
                gpuLast = p;
            }
        }

        string unit = useLoad ? "%" : "°";
        return new OsdGraphRender
        {
            HasData = cpuPoints.Count > 0 || gpuPoints.Count > 0,
            UsingLoad = useLoad,
            HasCpu = cpuPoints.Count > 0,
            HasGpu = gpuPoints.Count > 0,
            Min = lo,
            Max = hi,
            MinLabel = string.Format(CultureInfo.InvariantCulture, "{0:0}{1}", lo, unit),
            MaxLabel = string.Format(CultureInfo.InvariantCulture, "{0:0}{1}", hi, unit),
            CpuPoints = cpuPoints,
            GpuPoints = gpuPoints,
            CpuLast = cpuLast,
            GpuLast = gpuLast
        };
    }

    private void Prune(DateTime now)
    {
        DateTime cutoff = now - Window;
        int remove = 0;
        while (remove < _samples.Count && _samples[remove].Time < cutoff) remove++;
        if (remove > 0) _samples.RemoveRange(0, remove);
        while (_samples.Count > MaxSamples) _samples.RemoveAt(0);
    }

    private static double? Sanitize(double? value, double max)
    {
        if (!value.HasValue) return null;
        double v = value.Value;
        if (double.IsNaN(v) || double.IsInfinity(v) || v < 0 || v > max) return null;
        return v;
    }

    private static (double Lo, double Hi) ComputeRange(List<double> values, bool useLoad)
    {
        double min = values[0], max = values[0];
        for (int i = 1; i < values.Count; i++)
        {
            if (values[i] < min) min = values[i];
            if (values[i] > max) max = values[i];
        }

        double span = max - min;
        double pad = Math.Max(2.0, span * 0.1);
        double lo = min - pad;
        double hi = max + pad;

        // Keep at least a 10-unit window so a flat line is not stretched to full height.
        if (hi - lo < 10)
        {
            double center = (lo + hi) / 2.0;
            lo = center - 5;
            hi = center + 5;
        }

        lo = Math.Floor(lo);
        hi = Math.Ceiling(hi);

        if (useLoad)
        {
            lo = Math.Max(0, lo);
            hi = Math.Min(100, hi);
            if (hi - lo < 10)
            {
                if (lo <= 0) hi = Math.Min(100, lo + 10);
                else if (hi >= 100) lo = Math.Max(0, hi - 10);
                else { double center = (lo + hi) / 2.0; lo = center - 5; hi = center + 5; }
            }
        }
        else if (lo < 0)
        {
            hi -= lo;
            lo = 0;
        }

        if (hi <= lo) hi = lo + 1;
        return (lo, hi);
    }

    private static double MapY(double value, double lo, double hi, double plotTop, double plotHeight)
    {
        double t = (value - lo) / (hi - lo);
        if (double.IsNaN(t)) t = 0;
        t = Math.Clamp(t, 0, 1);
        return plotTop + (1.0 - t) * plotHeight;
    }
}
