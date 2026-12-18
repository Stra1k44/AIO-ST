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

    /// <summary>Default widget metrics (legacy tokens resolved to real CPU/GPU sensors): CPU temp/load, GPU temp/load.</summary>
    public const string DefaultWidgetItems = "cputemp,cpuload,gputemp,gpuload";
    public const double MinWidgetScale = 0.8;
    public const double MaxWidgetScale = 1.6;
    public const double DefaultWidgetScale = 1.0;
    public const int MinWidgetOpacity = 0;
    public const int MaxWidgetOpacity = 100;
    public const int DefaultWidgetOpacity = 80;
    public const string DefaultWidgetTextColor = "#FFFFFF";

    /// <summary>Palette offered in Settings (hex, uppercase).</summary>
    public static readonly string[] WidgetTextColors =
    {
        "#FFFFFF", "#8FD3FF", "#9BE6A8", "#FFD54F", "#FFA23D", "#FF6B6B", "#FF8FD0", "#B39DFF"
    };

    /// <summary>Selected widget sensors as CSV of ids (hw|name, order = row order; empty = placeholder).</summary>
    public static string WidgetItems { get; set; } = DefaultWidgetItems;

    /// <summary>Widget scale factor (0.8..1.6, default 1.0).</summary>
    public static double WidgetScale { get; set; } = DefaultWidgetScale;

    /// <summary>Widget background opacity in percent (0..100, default 80; 0 = fully transparent background).</summary>
    public static int WidgetOpacity { get; set; } = DefaultWidgetOpacity;

    /// <summary>Widget value text color as hex (#RRGGBB, default #FFFFFF).</summary>
    public static string WidgetTextColor { get; set; } = DefaultWidgetTextColor;

    /// <summary>Raised after widget display settings changed so the open widget re-applies without restart.</summary>
    public static event Action? WidgetSettingsChanged;

    /// <summary>Notifies the open widget that <see cref="WidgetItems"/>/<see cref="WidgetScale"/>/<see cref="WidgetOpacity"/> changed.</summary>
    public static void NotifyWidgetSettingsChanged()
    {
        try { WidgetSettingsChanged?.Invoke(); } catch { /* listener errors must not break settings */ }
    }

    /// <summary>Clamps a widget scale into 0.8..1.6 (non-finite → default 1.0).</summary>
    public static double ClampWidgetScale(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return DefaultWidgetScale;
        return Math.Clamp(value, MinWidgetScale, MaxWidgetScale);
    }

    /// <summary>Clamps widget opacity into 0..100.</summary>
    public static int ClampWidgetOpacity(int value) => Math.Clamp(value, MinWidgetOpacity, MaxWidgetOpacity);

    /// <summary>Alpha byte for a widget opacity percent: round(255 * opacity / 100).</summary>
    public static byte WidgetOpacityToAlpha(int opacity) =>
        (byte)Math.Clamp((int)Math.Round(255 * ClampWidgetOpacity(opacity) / 100.0), 0, 255);

    /// <summary>Normalizes a text color to uppercase #RRGGBB; null/invalid → default #FFFFFF.</summary>
    public static string NormalizeWidgetTextColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return DefaultWidgetTextColor;
        string s = color.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length == 4)
            s = "#" + new string(new[] { s[1], s[1], s[2], s[2], s[3], s[3] });
        if (s.Length != 7) return DefaultWidgetTextColor;
        for (int i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(s[i])) return DefaultWidgetTextColor;
        }
        return s.ToUpperInvariant();
    }

    /// <summary>
    /// Normalizes a widget selection CSV: trims, keeps legacy tokens (lowercased) or sensor ids
    /// (hw|name / hw|name|Kind, case preserved), drops invalid entries and duplicates, limits to
    /// 12 items and preserves order. Null → default set; an explicitly empty string stays empty.
    /// </summary>
    public static string NormalizeWidgetItems(string? items)
    {
        if (items is null) return DefaultWidgetItems;
        return string.Join(",", WidgetSensors.ParseTokens(items));
    }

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
        public string? Items { get; set; }
        public double? Scale { get; set; }
        public int? Opacity { get; set; }
        public string? TextColor { get; set; }
    }

    /// <summary>
    /// Restores the widget state saved by <see cref="SaveWidgetSettings"/>; never throws.
    /// Older widget.json files without Items/Scale/Opacity get the default metric set, scale 1.0 and 80 % opacity.
    /// </summary>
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
            // Null/empty property (old file / unset) → defaults; old legacy keys are kept and
            // mapped to real sensors later by WidgetSensors.ResolveItems.
            var normalized = dto.Items is null ? string.Empty : NormalizeWidgetItems(dto.Items);
            WidgetItems = string.IsNullOrEmpty(normalized) ? DefaultWidgetItems : normalized;
            WidgetScale = ClampWidgetScale(dto.Scale ?? DefaultWidgetScale);
            WidgetOpacity = ClampWidgetOpacity(dto.Opacity ?? DefaultWidgetOpacity);
            WidgetTextColor = NormalizeWidgetTextColor(dto.TextColor);
        }
        catch { /* corrupt/missing settings — keep defaults */ }
    }

    /// <summary>Persists the widget state (enabled flag, position, sensors, scale, opacity, color); never throws.</summary>
    public static void SaveWidgetSettings()
    {
        try
        {
            string? path = WidgetSettingsPath;
            if (path is null) return;
            var dto = new WidgetSettingsDto
            {
                Enabled = WidgetEnabled,
                X = WidgetX,
                Y = WidgetY,
                Items = NormalizeWidgetItems(WidgetItems),
                Scale = ClampWidgetScale(WidgetScale),
                Opacity = ClampWidgetOpacity(WidgetOpacity),
                TextColor = NormalizeWidgetTextColor(WidgetTextColor)
            };
            File.WriteAllText(path, JsonSerializer.Serialize(dto));
        }
        catch { /* read-only folder — state lives for this session only */ }
    }
}
