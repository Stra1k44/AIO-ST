using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using AIO.St.Core.Models;
using AIO.St.Stress.Models;

namespace AIO.St.App.Services;

/// <summary>Shared in-memory results so the report can include stress/benchmark runs.</summary>
public static class AppState
{
    private static readonly object Sync = new();

    public static List<StressResult> StressResults { get; } = new();
    public static List<BenchmarkResult> Benchmarks { get; } = new();

    public static void AddStress(StressResult result)
    {
        if (result is null) return;
        lock (Sync) StressResults.Add(result);
    }

    public static void AddBenchmarks(IEnumerable<BenchmarkResult> results)
    {
        if (results is null) return;
        lock (Sync) Benchmarks.AddRange(results);
    }

    public static List<StressResult> SnapshotStress()
    {
        lock (Sync) return StressResults.ToList();
    }

    public static List<BenchmarkResult> SnapshotBenchmarks()
    {
        lock (Sync) return Benchmarks.ToList();
    }
}

/// <summary>Application settings shared between Settings and Monitoring views.</summary>
public static class AppSettings
{
    public static int PollIntervalMs { get; set; } = 1000;

    /// <summary>Master switch for tray temperature alerts.</summary>
    public static bool AlertsEnabled { get; set; } = true;

    /// <summary>CPU temperature alert threshold, °C.</summary>
    public static double CpuTempLimitC { get; set; } = 85;

    /// <summary>GPU temperature alert threshold, °C.</summary>
    public static double GpuTempLimitC { get; set; } = 80;

    /// <summary>Folder for generated reports (empty = default log folder next to the exe).</summary>
    public static string ReportDir { get; set; } = string.Empty;

    /// <summary>LAN web dashboard (http://+:{WebDashPort}/).</summary>
    public static bool WebDashEnabled { get; set; }
    public static int WebDashPort { get; set; } = 8099;

    /// <summary>Optional access key for the web dashboard; empty = open access.</summary>
    public static string WebDashToken { get; set; } = string.Empty;

    /// <summary>Desktop widget (compact CPU/GPU overlay for small screens) enabled.</summary>
    public static bool WidgetEnabled { get; set; }

    /// <summary>Last widget position (DIP), null = default corner.</summary>
    public static double? WidgetX { get; set; }
    public static double? WidgetY { get; set; }

    private static bool? _osdGraphEnabled;

    /// <summary>
    /// OSD mini-graph mode (rolling CPU/GPU chart). Lazily restored from osd.json on first
    /// access and persisted on change; never throws.
    /// </summary>
    public static bool OsdGraphEnabled
    {
        get
        {
            bool? cached = _osdGraphEnabled;
            if (cached.HasValue) return cached.Value;
            bool loaded = LoadOsdGraphEnabled();
            _osdGraphEnabled = loaded;
            return loaded;
        }
        set
        {
            _osdGraphEnabled = value;
            SaveOsdGraphEnabled(value);
        }
    }

    private static string? OsdSettingsPath
    {
        get
        {
            try { return Path.Combine(AppPaths.LogDir, "osd.json"); }
            catch { return null; }
        }
    }

    private sealed class OsdSettingsDto
    {
        public bool GraphEnabled { get; set; } = true;
    }

    private static bool LoadOsdGraphEnabled()
    {
        try
        {
            string? path = OsdSettingsPath;
            if (path is null || !File.Exists(path)) return true;
            var dto = JsonSerializer.Deserialize<OsdSettingsDto>(File.ReadAllText(path));
            return dto?.GraphEnabled ?? true;
        }
        catch { return true; }
    }

    private static void SaveOsdGraphEnabled(bool enabled)
    {
        try
        {
            string? path = OsdSettingsPath;
            if (path is null) return;
            File.WriteAllText(path, JsonSerializer.Serialize(new OsdSettingsDto { GraphEnabled = enabled }));
        }
        catch { /* read-only folder — state lives for this session only */ }
    }

    private static string? WidgetSettingsPath
    {
        get
        {
            try { return Path.Combine(AppPaths.LogDir, "widget.json"); }
            catch { return null; }
        }
    }

    private sealed class WidgetSettingsDto
    {
        public bool Enabled { get; set; }
        public double? X { get; set; }
        public double? Y { get; set; }
    }

    /// <summary>Restores the widget state saved by <see cref="SaveWidgetSettings"/>; never throws.</summary>
    public static void LoadWidgetSettings()
    {
        try
        {
            string? path = WidgetSettingsPath;
            if (path is null || !File.Exists(path)) return;
            var dto = JsonSerializer.Deserialize<WidgetSettingsDto>(File.ReadAllText(path));
            if (dto is null) return;
            WidgetEnabled = dto.Enabled;
            WidgetX = dto.X;
            WidgetY = dto.Y;
        }
        catch { /* corrupt/missing settings — keep defaults */ }
    }

    /// <summary>Persists the widget state (enabled flag and position); never throws.</summary>
    public static void SaveWidgetSettings()
    {
        try
        {
            string? path = WidgetSettingsPath;
            if (path is null) return;
            var dto = new WidgetSettingsDto { Enabled = WidgetEnabled, X = WidgetX, Y = WidgetY };
            File.WriteAllText(path, JsonSerializer.Serialize(dto));
        }
        catch { /* read-only folder — state lives for this session only */ }
    }
}
