using System.Collections.ObjectModel;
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
}
