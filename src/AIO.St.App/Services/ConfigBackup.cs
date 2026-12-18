using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using AIO.St.App.Localization;
using AIO.St.App.ViewModels;
using AIO.St.Core.Services;
using Microsoft.Win32;

namespace AIO.St.App.Services;

/// <summary>Outcome of importing a configuration backup.</summary>
public sealed class ConfigBackupImportResult
{
    public bool Success { get; init; }
    public bool Cancelled { get; init; }
    public string Error { get; init; } = string.Empty;
    public string ImportedPath { get; init; } = string.Empty;
    public int ProfilesCount { get; init; }
    public int MonitorSlotsCount { get; init; }

    public static ConfigBackupImportResult CancelledResult() => new() { Cancelled = true };
    public static ConfigBackupImportResult Fail(string error) => new() { Success = false, Error = error ?? string.Empty };
    public static ConfigBackupImportResult Ok(string path, int profiles, int slots) => new()
    {
        Success = true,
        ImportedPath = path ?? string.Empty,
        ProfilesCount = profiles,
        MonitorSlotsCount = slots
    };
}

/// <summary>
/// One-file backup of the application configuration:
/// all AppSettings (including the web dashboard token), saved stress profiles,
/// monitor slots (monitor-slots.json) and the UI language.
/// </summary>
public static class ConfigBackup
{
    public const string BackupFilter = "AIO-ST backup (*.json)|*.json|All files (*.*)|*.*";
    public const string MonitorSlotsFileName = "monitor-slots.json";

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    // ------------------------------------------------------------------ capture / export

    /// <summary>File name suggested in the Save dialog: aio-st-backup-yyyyMMdd-HHmmss.json.</summary>
    public static string SuggestedFileName() =>
        $"aio-st-backup-{DateTime.Now:yyyyMMdd-HHmmss}.json";

    /// <summary>Builds the backup document from the live AppSettings and the files on disk.</summary>
    public static ConfigBackupData Capture()
    {
        return new ConfigBackupData
        {
            Format = ConfigBackupStore.FormatId,
            Version = ConfigBackupStore.FormatVersion,
            CreatedUtc = DateTime.UtcNow,
            Settings = new ConfigBackupSettings
            {
                PollIntervalMs = AppSettings.PollIntervalMs,
                AlertsEnabled = AppSettings.AlertsEnabled,
                CpuTempLimitC = AppSettings.CpuTempLimitC,
                GpuTempLimitC = AppSettings.GpuTempLimitC,
                ReportDir = AppSettings.ReportDir ?? string.Empty,
                WebDashEnabled = AppSettings.WebDashEnabled,
                WebDashPort = AppSettings.WebDashPort,
                WebDashToken = AppSettings.WebDashToken ?? string.Empty,
                Language = CurrentLanguage()
            },
            Profiles = ReadProfiles(),
            MonitorSlots = ReadMonitorSlots()
        };
    }

    /// <summary>Writes the whole configuration into one JSON file.</summary>
    public static bool ExportToFile(string path, out string error)
    {
        error = string.Empty;
        try
        {
            var data = Capture();
            ConfigBackupStore.WriteFile(path, data);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>SaveFileDialog → export. Returns false on cancel or error (error is empty on cancel).</summary>
    public static bool ExportWithDialog(string title, out string savedPath, out string error)
    {
        savedPath = string.Empty;
        error = string.Empty;
        try
        {
            var dlg = new SaveFileDialog
            {
                Title = title ?? string.Empty,
                Filter = BackupFilter,
                FileName = SuggestedFileName(),
                DefaultExt = ".json",
                AddExtension = true,
                OverwritePrompt = true
            };
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(docs) && Directory.Exists(docs)) dlg.InitialDirectory = docs;

            var owner = ActiveOwner();
            bool? ok = owner is not null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
            if (ok != true) return false;

            if (!ExportToFile(dlg.FileName, out error)) return false;
            savedPath = dlg.FileName;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    // ------------------------------------------------------------------ import

    /// <summary>
    /// Reads a backup file and applies it: AppSettings (all properties), saved stress profiles
    /// (the folder is replaced), monitor-slots.json and the UI language. Returns true/false + status.
    /// </summary>
    public static ConfigBackupImportResult ImportFromFile(string path)
    {
        if (!ConfigBackupStore.TryReadFile(path, out var data, out var readError))
            return ConfigBackupImportResult.Fail(readError);

        if (!string.Equals(data.Format, ConfigBackupStore.FormatId, StringComparison.OrdinalIgnoreCase))
            return ConfigBackupImportResult.Fail("Это не файл резервной копии AIO-ST");

        try
        {
            int profiles = WriteProfiles(data.Profiles);
            int slots = WriteMonitorSlots(data.MonitorSlots);
            ApplySettings(data.Settings ?? new ConfigBackupSettings());
            ApplyLanguage(data.Settings?.Language);
            return ConfigBackupImportResult.Ok(path, profiles, slots);
        }
        catch (Exception ex)
        {
            return ConfigBackupImportResult.Fail(ex.Message);
        }
    }

    /// <summary>
    /// OpenFileDialog → confirmation → import. A cancelled dialog or declined confirmation
    /// returns Cancelled = true (not an error).
    /// </summary>
    public static ConfigBackupImportResult ImportWithDialog(string title, string confirmText, string confirmCaption, string? filter = null)
    {
        try
        {
            var dlg = new OpenFileDialog
            {
                Title = title ?? string.Empty,
                Filter = filter ?? BackupFilter,
                CheckFileExists = true,
                Multiselect = false,
                DefaultExt = ".json"
            };
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrEmpty(docs) && Directory.Exists(docs)) dlg.InitialDirectory = docs;

            var owner = ActiveOwner();
            bool? ok = owner is not null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
            if (ok != true) return ConfigBackupImportResult.CancelledResult();

            // Explicit confirmation: importing replaces settings, profiles and monitor slots.
            MessageBoxResult answer;
            if (owner is not null)
                answer = MessageBox.Show(owner, confirmText, confirmCaption, MessageBoxButton.YesNo, MessageBoxImage.Question);
            else
                answer = MessageBox.Show(confirmText, confirmCaption, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return ConfigBackupImportResult.CancelledResult();

            return ImportFromFile(dlg.FileName);
        }
        catch (Exception ex)
        {
            return ConfigBackupImportResult.Fail(ex.Message);
        }
    }

    // ------------------------------------------------------------------ settings

    private static void ApplySettings(ConfigBackupSettings s)
    {
        AppSettings.PollIntervalMs = s.PollIntervalMs <= 0 ? 1000 : Math.Clamp(s.PollIntervalMs, 250, 10000);
        AppSettings.AlertsEnabled = s.AlertsEnabled;
        AppSettings.CpuTempLimitC = SanitizeLimit(s.CpuTempLimitC, 85);
        AppSettings.GpuTempLimitC = SanitizeLimit(s.GpuTempLimitC, 80);
        AppSettings.ReportDir = (s.ReportDir ?? string.Empty).Trim();
        AppSettings.WebDashPort = s.WebDashPort is >= 1 and <= 65535 ? s.WebDashPort : 8099;
        AppSettings.WebDashToken = (s.WebDashToken ?? string.Empty).Trim();

        // Restart the dashboard host so a changed port/token takes effect immediately.
        try { WebDashboardHost.Apply(false); } catch { }
        if (s.WebDashEnabled)
        {
            try { WebDashboardHost.Apply(true); } catch { }
        }
        else
        {
            try { WebDashboardHost.SetToken(AppSettings.WebDashToken); } catch { }
        }
    }

    private static double SanitizeLimit(double value, double fallback)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return fallback;
        return Math.Clamp(value, AlertsService.MinLimitC, AlertsService.MaxLimitC);
    }

    private static string CurrentLanguage() => NormalizeLanguage(Loc.Instance.Culture);

    private static string NormalizeLanguage(string? code)
    {
        var value = (code ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length >= 2) value = value[..2];
        return value is "ru" or "en" ? value : string.Empty;
    }

    private static void ApplyLanguage(string? code)
    {
        var lang = NormalizeLanguage(code);
        if (lang.Length == 0) return;
        try
        {
            if (!string.Equals(Loc.Instance.Culture, lang, StringComparison.OrdinalIgnoreCase))
                Loc.Instance.Culture = lang;
        }
        catch { /* language switch is best-effort */ }
    }

    // ------------------------------------------------------------------ profiles

    private static List<ConfigBackupProfile> ReadProfiles()
    {
        var list = new List<ConfigBackupProfile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var dir = AppPaths.ProfilesDir;
            if (!Directory.Exists(dir)) return list;

            var files = Directory.GetFiles(dir, "*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                try
                {
                    var p = JsonSerializer.Deserialize<StressProfileData>(File.ReadAllText(file), ConfigBackupStore.JsonOptions);
                    if (p is null) continue;
                    if (string.IsNullOrWhiteSpace(p.Name)) p.Name = Path.GetFileNameWithoutExtension(file);
                    p.Name = p.Name.Trim();
                    if (string.IsNullOrWhiteSpace(p.Kind)) p.Kind = "Cpu";
                    if (p.DurationSec < 1) p.DurationSec = 900;
                    if (!seen.Add(p.Name)) continue;
                    list.Add(new ConfigBackupProfile
                    {
                        Name = p.Name,
                        Kind = p.Kind,
                        DurationSec = p.DurationSec,
                        MaxTempC = p.MaxTempC,
                        MaxGpuTempC = p.MaxGpuTempC,
                        Threads = p.Threads,
                        StopOnFirstError = p.StopOnFirstError,
                        Mode = p.Mode,
                        LoadType = p.LoadType
                    });
                }
                catch { /* skip malformed profile file */ }
            }
        }
        catch { /* profiles dir unavailable -> export zero profiles */ }
        return list;
    }

    /// <summary>Replaces the saved profiles folder with the profiles from the backup.</summary>
    private static int WriteProfiles(IEnumerable<ConfigBackupProfile>? profiles)
    {
        var dir = AppPaths.ProfilesDir;
        Directory.CreateDirectory(dir);

        foreach (var old in Directory.GetFiles(dir, "*.json"))
        {
            try { File.Delete(old); } catch { /* best-effort cleanup */ }
        }

        var written = 0;
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (profiles is null) return 0;

        foreach (var p in profiles)
        {
            if (p is null) continue;
            var name = (p.Name ?? string.Empty).Trim();
            if (name.Length == 0) name = "profile-" + (written + 1);
            if (!usedNames.Add(name)) continue;

            var safe = SafeFileName(name);
            if (safe.Length == 0) continue;
            if (!usedFiles.Add(safe)) continue;

            var data = new ConfigBackupProfile
            {
                Name = name,
                Kind = string.IsNullOrWhiteSpace(p.Kind) ? "Cpu" : p.Kind,
                DurationSec = p.DurationSec < 1 ? 900 : p.DurationSec,
                MaxTempC = p.MaxTempC,
                MaxGpuTempC = p.MaxGpuTempC,
                Threads = p.Threads,
                StopOnFirstError = p.StopOnFirstError,
                Mode = string.IsNullOrWhiteSpace(p.Mode) ? "Normal" : p.Mode,
                LoadType = string.IsNullOrWhiteSpace(p.LoadType) ? "Steady" : p.LoadType
            };
            var path = Path.Combine(dir, safe + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(data, ConfigBackupStore.JsonOptions), Utf8NoBom);
            written++;
        }
        return written;
    }

    /// <summary>Same file-name sanitizing as StressViewModel so profiles open after restart.</summary>
    private static string SafeFileName(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0) return string.Empty;
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
            sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        var result = sb.ToString().Trim().TrimEnd('.');
        if (result.Length > 64) result = result[..64].Trim();
        return result;
    }

    // ------------------------------------------------------------------ monitor slots

    private static List<string> ReadMonitorSlots()
    {
        var result = new List<string>();
        try
        {
            var path = Path.Combine(AppPaths.LogDir, MonitorSlotsFileName);
            if (!File.Exists(path)) return result;
            var text = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            var root = doc.RootElement;
            JsonElement array;
            if (root.ValueKind == JsonValueKind.Array)
            {
                array = root;
            }
            else if (root.ValueKind == JsonValueKind.Object && TryGetSlotsProperty(root, out var slotsProp)
                     && slotsProp.ValueKind == JsonValueKind.Array)
            {
                array = slotsProp;
            }
            else
            {
                return result;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) continue;
                var key = item.GetString();
                if (string.IsNullOrWhiteSpace(key)) continue;
                if (seen.Add(key!)) result.Add(key!);
            }
        }
        catch { /* missing or corrupted slots file -> export empty list */ }
        return result;
    }

    private static bool TryGetSlotsProperty(JsonElement obj, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, "slots", StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private sealed class SlotsDto
    {
        public List<string> slots { get; set; } = new();
    }

    /// <summary>Overwrites log/monitor-slots.json with the backup's sensor keys.</summary>
    private static int WriteMonitorSlots(IEnumerable<string>? slots)
    {
        var dir = AppPaths.LogDir;
        Directory.CreateDirectory(dir);

        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (slots is not null)
        {
            foreach (var raw in slots)
            {
                var key = (raw ?? string.Empty).Trim();
                if (key.Length == 0) continue;
                if (seen.Add(key)) keys.Add(key);
            }
        }

        var path = Path.Combine(dir, MonitorSlotsFileName);
        var json = JsonSerializer.Serialize(new SlotsDto { slots = keys }, ConfigBackupStore.JsonOptions);
        File.WriteAllText(path, json, Utf8NoBom);
        return keys.Count;
    }

    private static Window? ActiveOwner()
    {
        try
        {
            var app = Application.Current;
            if (app is null) return null;
            if (app.MainWindow is { IsVisible: true } main) return main;
            return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.IsActive)
                   ?? app.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible);
        }
        catch { return null; }
    }
}
