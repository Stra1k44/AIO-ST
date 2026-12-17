using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AIO.St.Stress.Models;

namespace AIO.St.App.Services;

/// <summary>One benchmark measurement stored in a history snapshot file.</summary>
public sealed class BenchEntry
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("score")] public double Score { get; set; }
    [JsonPropertyName("unit")] public string Unit { get; set; } = "";
    [JsonPropertyName("details")] public string Details { get; set; } = "";
    [JsonPropertyName("date")] public string Date { get; set; } = "";
}

/// <summary>A loaded history file: one RunAll snapshot.</summary>
public sealed class BenchSnapshot
{
    public string Path { get; init; } = "";
    public string FileName { get; init; } = "";
    public DateTimeOffset? SavedAt { get; init; }
    public List<BenchEntry> Entries { get; init; } = new();
}

/// <summary>
/// Persists benchmark runs to %USERPROFILE%\Documents\AIO-ST\benchmarks\bench-yyyyMMdd-HHmmss.json.
/// Each file is a JSON array of { name, score, unit, details, date }. Never throws on read.
/// </summary>
public static class BenchHistory
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string DirectoryPath { get; } = ResolveDirectory();

    private static string ResolveDirectory()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home))
            home = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return System.IO.Path.Combine(home, "Documents", "AIO-ST", "benchmarks");
    }

    /// <summary>Saves a run and returns the created file path. Throws on IO errors (caller shows status).</summary>
    public static string Save(IEnumerable<BenchmarkResult> results, DateTimeOffset? when = null)
    {
        var ts = when ?? DateTimeOffset.Now;
        var iso = ts.ToString("O", CultureInfo.InvariantCulture);
        var entries = new List<BenchEntry>();
        foreach (var r in results)
        {
            if (r is null) continue;
            entries.Add(new BenchEntry
            {
                Name = Clean(r.Name),
                Score = r.Score,
                Unit = Clean(r.Unit),
                Details = Clean(r.Details),
                Date = iso
            });
        }

        System.IO.Directory.CreateDirectory(DirectoryPath);
        var stamp = ts.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = System.IO.Path.Combine(DirectoryPath, $"bench-{stamp}.json");
        for (int n = 2; System.IO.File.Exists(path); n++)
            path = System.IO.Path.Combine(DirectoryPath, $"bench-{stamp}-{n}.json");

        var json = JsonSerializer.Serialize(entries, JsonOptions);
        var tmp = path + ".tmp";
        System.IO.File.WriteAllText(tmp, json, new UTF8Encoding(false));
        System.IO.File.Move(tmp, path, overwrite: true);
        return path;
    }

    private static string Clean(string? s) => (s ?? "").Replace(' ', ' ');

    /// <summary>Most recent saved snapshots, newest first. Unreadable files are skipped.</summary>
    public static List<BenchSnapshot> LoadRecent(int max = 2)
    {
        var list = new List<BenchSnapshot>();
        if (max <= 0) return list;
        try
        {
            if (!System.IO.Directory.Exists(DirectoryPath)) return list;
            var files = System.IO.Directory.GetFiles(DirectoryPath, "bench-*.json")
                .OrderByDescending(f => System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .Take(max);
            foreach (var f in files)
            {
                var snap = TryRead(f);
                if (snap is not null) list.Add(snap);
            }
        }
        catch { }
        return list;
    }

    private static BenchSnapshot? TryRead(string path)
    {
        try
        {
            var json = System.IO.File.ReadAllText(path, Encoding.UTF8);
            var entries = JsonSerializer.Deserialize<List<BenchEntry>>(json, JsonOptions);
            if (entries is null || entries.Count == 0) return null;
            DateTimeOffset? saved = null;
            var first = entries.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e?.Date));
            if (first is not null && DateTimeOffset.TryParse(first.Date, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var d))
                saved = d;
            return new BenchSnapshot
            {
                Path = path,
                FileName = System.IO.Path.GetFileName(path),
                SavedAt = saved,
                Entries = entries.Where(e => e is not null).ToList()
            };
        }
        catch
        {
            return null;
        }
    }
}
