using System;
using System.IO;

namespace AIO.St.App.Services;

/// <summary>
/// Portable output locations: everything AIO-ST writes (logs, reports, PDF, AI markdown,
/// sensors CSV, benchmark history, profiles) goes to &lt;exe dir&gt;\log — next to the app,
/// not into the user's Documents. Falls back to Documents\AIO-ST if the folder is read-only.
/// </summary>
public static class AppPaths
{
    private static string? _logDir;

    /// <summary>Root folder for all output files: <exe dir>\log.</summary>
    public static string LogDir => _logDir ??= Resolve();

    /// <summary>Saved stress profiles: <see cref="LogDir"/>\profiles.</summary>
    public static string ProfilesDir => Path.Combine(LogDir, "profiles");

    /// <summary>Benchmark history: <see cref="LogDir"/>\benchmarks.</summary>
    public static string BenchmarksDir => Path.Combine(LogDir, "benchmarks");

    /// <summary>Saved stress scenarios (playlists): <see cref="LogDir"/>/scenarios.</summary>
    public static string ScenariosDir => Path.Combine(LogDir, "scenarios");

    private static string Resolve()
    {
        string baseDir = AppContext.BaseDirectory;
        string candidate = Path.Combine(baseDir, "log");
        try
        {
            Directory.CreateDirectory(candidate);
            string probe = Path.Combine(candidate, ".wtest");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return candidate;
        }
        catch
        {
            try
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string fallback = Path.Combine(docs, "AIO-ST");
                Directory.CreateDirectory(fallback);
                return fallback;
            }
            catch
            {
                return baseDir;
            }
        }
    }
}
