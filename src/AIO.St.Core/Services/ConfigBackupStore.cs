using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIO.St.Core.Services;

/// <summary>Settings part of a configuration backup (mirrors AppSettings plus the UI language).</summary>
public sealed class ConfigBackupSettings
{
    [JsonPropertyName("pollIntervalMs")] public int PollIntervalMs { get; set; } = 1000;
    [JsonPropertyName("alertsEnabled")] public bool AlertsEnabled { get; set; } = true;
    [JsonPropertyName("cpuTempLimitC")] public double CpuTempLimitC { get; set; } = 85;
    [JsonPropertyName("gpuTempLimitC")] public double GpuTempLimitC { get; set; } = 80;
    [JsonPropertyName("reportDir")] public string ReportDir { get; set; } = string.Empty;
    [JsonPropertyName("webDashEnabled")] public bool WebDashEnabled { get; set; }
    [JsonPropertyName("webDashPort")] public int WebDashPort { get; set; } = 8099;
    [JsonPropertyName("webDashToken")] public string WebDashToken { get; set; } = string.Empty;

    /// <summary>UI culture code ("ru"/"en"); empty = keep current.</summary>
    [JsonPropertyName("language")] public string Language { get; set; } = string.Empty;
}

/// <summary>A saved stress profile inside a backup; same field names as StressProfileData.</summary>
public sealed class ConfigBackupProfile
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = "Cpu";
    [JsonPropertyName("durationSec")] public int DurationSec { get; set; } = 900;
    [JsonPropertyName("maxTempC")] public double MaxTempC { get; set; } = 90;
    [JsonPropertyName("maxGpuTempC")] public double MaxGpuTempC { get; set; }
    [JsonPropertyName("threads")] public int Threads { get; set; }
    [JsonPropertyName("stopOnFirstError")] public bool StopOnFirstError { get; set; }
    [JsonPropertyName("mode")] public string Mode { get; set; } = "Normal";
    [JsonPropertyName("loadType")] public string LoadType { get; set; } = "Steady";
}

/// <summary>Complete configuration backup: all AppSettings, stress profiles, monitor slots and language.</summary>
public sealed class ConfigBackupData
{
    [JsonPropertyName("format")] public string Format { get; set; } = ConfigBackupStore.FormatId;
    [JsonPropertyName("version")] public int Version { get; set; } = ConfigBackupStore.FormatVersion;
    [JsonPropertyName("createdUtc")] public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("settings")] public ConfigBackupSettings Settings { get; set; } = new();
    [JsonPropertyName("profiles")] public List<ConfigBackupProfile> Profiles { get; set; } = new();
    [JsonPropertyName("monitorSlots")] public List<string> MonitorSlots { get; set; } = new();
}

/// <summary>
/// Pure serialization / file layer of the configuration backup. Kept in Core so it can be
/// unit-tested without WPF; the App-side ConfigBackup maps AppSettings and files onto it.
/// </summary>
public static class ConfigBackupStore
{
    public const string FormatId = "aio-st-config-backup";
    public const int FormatVersion = 1;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Serialize(ConfigBackupData data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        return JsonSerializer.Serialize(data, JsonOptions);
    }

    /// <summary>
    /// Parses a backup JSON. Never throws: malformed JSON (truncated, empty, array root,
    /// wrong value types) returns false with a human-readable error.
    /// </summary>
    public static bool TryDeserialize(string? json, out ConfigBackupData data, out string error)
    {
        data = new ConfigBackupData();
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Файл пуст";
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "Ожидается JSON-объект резервной копии";
                return false;
            }
            if (!TryGetRootString(doc.RootElement, "format", out var format) || string.IsNullOrWhiteSpace(format))
            {
                error = "Это не файл резервной копии AIO-ST";
                return false;
            }

            var parsed = doc.RootElement.Deserialize<ConfigBackupData>(JsonOptions);
            if (parsed is null)
            {
                error = "Не удалось прочитать данные резервной копии";
                return false;
            }

            parsed.Format = format;
            parsed.Settings ??= new ConfigBackupSettings();
            parsed.Settings.ReportDir ??= string.Empty;
            parsed.Settings.WebDashToken ??= string.Empty;
            parsed.Settings.Language ??= string.Empty;
            parsed.Profiles ??= new List<ConfigBackupProfile>();
            parsed.MonitorSlots ??= new List<string>();
            data = parsed;
            return true;
        }
        catch (JsonException ex)
        {
            error = string.IsNullOrWhiteSpace(ex.Message) ? "Некорректный JSON" : ex.Message;
            return false;
        }
        catch (NotSupportedException ex)
        {
            error = string.IsNullOrWhiteSpace(ex.Message) ? "Неподдерживаемый формат резервной копии" : ex.Message;
            return false;
        }
        catch (ArgumentException ex)
        {
            error = string.IsNullOrWhiteSpace(ex.Message) ? "Некорректный JSON" : ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            error = string.IsNullOrWhiteSpace(ex.Message) ? "Не удалось прочитать резервную копию" : ex.Message;
            return false;
        }
    }

    /// <summary>Reads a string property from the root object, matching names case-insensitively.</summary>
    private static bool TryGetRootString(JsonElement obj, string name, out string value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (!string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                value = prop.Value.GetString() ?? string.Empty;
                return true;
            }
            value = string.Empty;
            return false;
        }
        value = string.Empty;
        return false;
    }

    /// <summary>Reads and parses a backup file; never throws.</summary>
    public static bool TryReadFile(string? path, out ConfigBackupData data, out string error)
    {
        data = new ConfigBackupData();
        error = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                error = "Путь к файлу не задан";
                return false;
            }
            if (!File.Exists(path))
            {
                error = "Файл не найден: " + path;
                return false;
            }
            return TryDeserialize(File.ReadAllText(path), out data, out error);
        }
        catch (Exception ex)
        {
            error = string.IsNullOrWhiteSpace(ex.Message) ? "Не удалось прочитать файл" : ex.Message;
            return false;
        }
    }

    /// <summary>Writes the backup as UTF-8 (no BOM) with indented JSON.</summary>
    public static void WriteFile(string path, ConfigBackupData data)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Backup path is empty", nameof(path));
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(full, Serialize(data), new UTF8Encoding(false));
    }
}
