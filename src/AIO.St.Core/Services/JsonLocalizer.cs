using System.Reflection;
using System.Text.Json;

namespace AIO.St.Core.Services;

/// <summary>
/// JSON-backed localizer. Strings live in the embedded resources
/// <c>Localization/Strings.ru.json</c> and <c>Localization/Strings.en.json</c>
/// (flat "key": "value" objects). Russian is the default culture; any culture
/// that is not "en" falls back to Russian. A missing key (or broken JSON)
/// returns the key itself, never throws.
/// </summary>
public sealed class JsonLocalizer : ILocalizer
{
    private readonly Dictionary<string, string> _ru = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _en = new(StringComparer.OrdinalIgnoreCase);
    private string _culture = "ru";

    public JsonLocalizer() : this("ru")
    {
    }

    public JsonLocalizer(string? culture)
    {
        try
        {
            LoadInto(_ru, "Strings.ru.json");
            LoadInto(_en, "Strings.en.json");
        }
        catch { /* dictionaries stay (partially) empty -> L() returns the key */ }

        Culture = culture ?? "ru";
    }

    public string Culture
    {
        get { return _culture; }
        set
        {
            string v = (value ?? "").Trim().ToLowerInvariant();
            if (v.Length == 0) { _culture = "ru"; return; }
            _culture = v.StartsWith("en", StringComparison.Ordinal) ? "en" : "ru";
        }
    }

    public string L(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";

        try
        {
            Dictionary<string, string> primary = _culture == "en" ? _en : _ru;
            string? value;
            if (primary.TryGetValue(key, out value) && value != null) return value;

            // Fallback: Russian table, then the key itself.
            if (_culture != "ru" && _ru.TryGetValue(key, out value) && value != null) return value;
        }
        catch { }

        return key;
    }

    public string this[string key]
    {
        get { return L(key); }
    }

    // ---------------------------------------------------------------- loading

    private static void LoadInto(Dictionary<string, string> target, string fileName)
    {
        try
        {
            var asm = typeof(JsonLocalizer).Assembly;
            string? resourceName = FindResource(asm, fileName);
            if (resourceName == null) return;

            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null) return;

            using var reader = new StreamReader(stream);
            string json = reader.ReadToEnd();
            if (string.IsNullOrWhiteSpace(json)) return;

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                try
                {
                    if (string.IsNullOrEmpty(prop.Name)) continue;
                    if (prop.Value.ValueKind == JsonValueKind.String)
                        target[prop.Name] = prop.Value.GetString() ?? "";
                    else if (prop.Value.ValueKind == JsonValueKind.Number ||
                             prop.Value.ValueKind == JsonValueKind.True ||
                             prop.Value.ValueKind == JsonValueKind.False)
                        target[prop.Name] = prop.Value.GetRawText();
                }
                catch { }
            }
        }
        catch { }
    }

    private static string? FindResource(Assembly asm, string fileName)
    {
        try
        {
            string[] names = asm.GetManifestResourceNames();
            // Exact suffix match first, then a case-insensitive / no-dot variant.
            foreach (var n in names)
            {
                if (n.EndsWith("Localization." + fileName, StringComparison.OrdinalIgnoreCase)) return n;
            }
            foreach (var n in names)
            {
                if (n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase)) return n;
            }
            string compact = fileName.Replace(".", "").ToLowerInvariant();
            foreach (var n in names)
            {
                string lower = n.ToLowerInvariant();
                if (lower.EndsWith(compact)) return n;
            }
        }
        catch { }
        return null;
    }
}
