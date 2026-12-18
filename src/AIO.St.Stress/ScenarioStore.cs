using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AIO.St.Stress.Models;

namespace AIO.St.Stress;

/// <summary>Загрузка/сохранение сценариев стресса в JSON (папка scenarios, как profiles у приложения).</summary>
public static class ScenarioStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string? _defaultDir;

    /// <summary>Портативная папка по умолчанию: &lt;exe&gt;\log\scenarios, иначе Documents\AIO-ST\scenarios.</summary>
    public static string DefaultDirectory => _defaultDir ??= ResolveDefaultDirectory();

    private static string ResolveDefaultDirectory()
    {
        try
        {
            string candidate = Path.Combine(AppContext.BaseDirectory, "log", "scenarios");
            Directory.CreateDirectory(candidate);
            return candidate;
        }
        catch
        {
            try
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string fallback = Path.Combine(docs, "AIO-ST", "scenarios");
                Directory.CreateDirectory(fallback);
                return fallback;
            }
            catch
            {
                return Path.Combine(AppContext.BaseDirectory, "scenarios");
            }
        }
    }

    public static string SafeFileName(string? name)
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

    public static string Serialize(Scenario scenario) => JsonSerializer.Serialize(scenario, JsonOptions);

    public static Scenario? Deserialize(string json)
    {
        try
        {
            var s = JsonSerializer.Deserialize<Scenario>(json, JsonOptions);
            return Normalize(s, null);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Читает сценарий из файла; null, если файл битый или отсутствует.</summary>
    public static Scenario? LoadFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var s = JsonSerializer.Deserialize<Scenario>(File.ReadAllText(path), JsonOptions);
            return Normalize(s, Path.GetFileNameWithoutExtension(path));
        }
        catch
        {
            return null;
        }
    }

    private static Scenario? Normalize(Scenario? scenario, string? fallbackName)
    {
        if (scenario is null) return null;
        if (string.IsNullOrWhiteSpace(scenario.Name))
            scenario.Name = (fallbackName ?? string.Empty).Trim();
        scenario.Steps ??= new List<ScenarioStep>();
        scenario.Steps.RemoveAll(s => s is null);
        return scenario;
    }

    /// <summary>Все сохранённые сценарии из папки (отсортированы по имени).</summary>
    public static List<Scenario> LoadAll(string? dir = null)
    {
        var list = new List<Scenario>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string folder = dir ?? DefaultDirectory;
            if (!Directory.Exists(folder)) return list;
            foreach (var file in Directory.GetFiles(folder, "*.json"))
            {
                var s = LoadFile(file);
                if (s is null || string.IsNullOrWhiteSpace(s.Name)) continue;
                if (!seen.Add(s.Name)) continue;
                list.Add(s);
            }
        }
        catch
        {
            // нет папки/доступа — пустой список
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    /// <summary>Сохраняет сценарий в &lt;dir&gt;\&lt;safe name&gt;.json и возвращает путь.</summary>
    public static string Save(Scenario scenario, string? dir = null)
    {
        if (scenario is null) throw new ArgumentNullException(nameof(scenario));
        string name = (scenario.Name ?? string.Empty).Trim();
        string safe = SafeFileName(name);
        if (safe.Length == 0) throw new ArgumentException("не задано имя сценария", nameof(scenario));

        string folder = dir ?? DefaultDirectory;
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, safe + ".json");
        scenario.Name = name;
        File.WriteAllText(path, Serialize(scenario), new UTF8Encoding(false));
        return path;
    }

    public static bool Delete(string name, string? dir = null)
    {
        try
        {
            string safe = SafeFileName(name);
            if (safe.Length == 0) return false;
            string path = Path.Combine(dir ?? DefaultDirectory, safe + ".json");
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Находит сценарий по пути к .json, имени встроенного пресета или имени сохранённого сценария.</summary>
    public static Scenario? Resolve(string? nameOrPath, string? dir = null)
    {
        string text = (nameOrPath ?? string.Empty).Trim().Trim('"');
        if (text.Length == 0) return null;

        if (File.Exists(text))
            return LoadFile(text);

        var preset = ScenarioPresets.Find(text);
        if (preset is not null) return preset;

        string folder = dir ?? DefaultDirectory;
        foreach (var s in LoadAll(folder))
        {
            if (string.Equals(s.Name, text, StringComparison.OrdinalIgnoreCase))
                return s;
        }

        // Прямое совпадение по имени файла (на случай, если имя внутри JSON отличается).
        string byFile = Path.Combine(folder, SafeFileName(text) + ".json");
        if (File.Exists(byFile)) return LoadFile(byFile);

        return null;
    }
}
