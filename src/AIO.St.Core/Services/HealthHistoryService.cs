using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIO.St.Core.Services;

/// <summary>One saved health check: the JSON element of log\health-history.json.</summary>
public sealed class HealthHistoryEntry
{
    [JsonPropertyName("timestamp")] public DateTime Timestamp { get; set; }
    [JsonPropertyName("score")] public int Score { get; set; }
    [JsonPropertyName("cpuTemp")] public double? CpuTemp { get; set; }
    [JsonPropertyName("gpuTemp")] public double? GpuTemp { get; set; }
    [JsonPropertyName("diskWear")] public int? DiskWear { get; set; }
    [JsonPropertyName("verdictOverall")] public string VerdictOverall { get; set; } = "Unknown";

    /// <summary>Axis key ("smart"/"stress"/"sensors"/"events"/"battery"/"devices") → score 0..100.</summary>
    [JsonPropertyName("breakdown")] public Dictionary<string, int>? Breakdown { get; set; }
}

/// <summary>
/// Persists health-score snapshots to &lt;exe dir&gt;\log\health-history.json (array of
/// <see cref="HealthHistoryEntry"/>). Keeps at most <see cref="MaxEntries"/> newest entries
/// (older ones are dropped from the front). Reading never throws — a missing or corrupted
/// file simply yields an empty list. Writes are atomic (tmp file + move).
/// </summary>
public sealed class HealthHistoryService
{
    /// <summary>History cap: the file never holds more than this many entries.</summary>
    public const int MaxEntries = 200;

    public const string FileName = "health-history.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<string> DefaultFilePath = new(ResolveDefaultPath);

    private readonly object _sync = new();

    /// <summary>Full path of the history file.</summary>
    public string FilePath { get; }

    /// <param name="filePath">Explicit file path (tests); null/empty = &lt;exe dir&gt;\log\health-history.json.</param>
    public HealthHistoryService(string? filePath = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath.Value : filePath;
    }

    /// <summary>Default history file next to the executable (falls back to Documents\AIO-ST).</summary>
    public static string DefaultPath => DefaultFilePath.Value;

    private static string ResolveDefaultPath()
    {
        try
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "log");
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".hwtest");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return Path.Combine(dir, FileName);
        }
        catch
        {
            try
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string fallback = Path.Combine(docs, "AIO-ST");
                Directory.CreateDirectory(fallback);
                return Path.Combine(fallback, FileName);
            }
            catch
            {
                return Path.Combine(AppContext.BaseDirectory, FileName);
            }
        }
    }

    /// <summary>Builds a snapshot entry from a score result; null metrics are stored as null.</summary>
    public static HealthHistoryEntry FromScore(
        HealthScoreResult result,
        string? verdictOverall,
        double? cpuTemp = null,
        double? gpuTemp = null,
        int? diskWear = null,
        DateTime? timestamp = null)
    {
        var r = result ?? new HealthScoreResult();
        return new HealthHistoryEntry
        {
            Timestamp = timestamp ?? DateTime.Now,
            Score = r.Score,
            CpuTemp = RoundTemp(cpuTemp),
            GpuTemp = RoundTemp(gpuTemp),
            DiskWear = diskWear,
            VerdictOverall = string.IsNullOrWhiteSpace(verdictOverall) ? "Unknown" : verdictOverall!.Trim(),
            Breakdown = r.Breakdown()
        };
    }

    private static double? RoundTemp(double? value)
    {
        if (!value.HasValue) return null;
        double v = value.Value;
        if (double.IsNaN(v) || double.IsInfinity(v)) return null;
        return Math.Round(v, 1);
    }

    /// <summary>All saved entries, oldest first. Missing or corrupted file → empty list; never throws.</summary>
    public List<HealthHistoryEntry> Load()
    {
        lock (_sync) return LoadCore();
    }

    private List<HealthHistoryEntry> LoadCore()
    {
        try
        {
            if (!File.Exists(FilePath)) return new List<HealthHistoryEntry>();
            string json = File.ReadAllText(FilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) return new List<HealthHistoryEntry>();
            var list = JsonSerializer.Deserialize<List<HealthHistoryEntry?>>(json, JsonOptions);
            if (list is null) return new List<HealthHistoryEntry>();
            return list
                .Where(e => e is not null)
                .Select(e => e!)
                .OrderBy(e => e.Timestamp)
                .ToList();
        }
        catch
        {
            return new List<HealthHistoryEntry>();
        }
    }

    /// <summary>
    /// Adds one entry to the history (loads → appends → trims to <see cref="MaxEntries"/> newest → saves).
    /// Returns false when the entry is null or the file could not be written; never throws.
    /// </summary>
    public bool Append(HealthHistoryEntry? entry)
    {
        if (entry is null) return false;
        lock (_sync)
        {
            var list = LoadCore();
            list.Add(entry);
            list = list.OrderBy(e => e.Timestamp).ToList();
            return SaveCore(list);
        }
    }

    /// <summary>
    /// Replaces the whole history: entries are sorted by timestamp and trimmed to the
    /// <see cref="MaxEntries"/> newest. Returns false on IO errors; never throws.
    /// </summary>
    public bool Save(IReadOnlyList<HealthHistoryEntry>? entries)
    {
        lock (_sync) return SaveCore(entries);
    }

    private bool SaveCore(IReadOnlyList<HealthHistoryEntry>? entries)
    {
        try
        {
            var list = (entries ?? Array.Empty<HealthHistoryEntry>())
                .Where(e => e is not null)
                .Select(e => e!)
                .OrderBy(e => e.Timestamp)
                .ToList();
            if (list.Count > MaxEntries)
                list = list.Skip(list.Count - MaxEntries).ToList();

            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(list, JsonOptions);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, FilePath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Removes the history file (empty array is written). Never throws.</summary>
    public bool Clear() => Save(new List<HealthHistoryEntry>());

    /// <summary>Formats a timestamp for display in the history table/log (ISO round-trip).</summary>
    public static string FormatTimestamp(DateTime timestamp) =>
        timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
