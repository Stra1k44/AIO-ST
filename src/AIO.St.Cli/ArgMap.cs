using System;
using System.Collections.Generic;
using System.Globalization;

namespace AIO.St.Cli;

/// <summary>
/// Ручной разбор аргументов командной строки: опции вида <c>--name value</c>,
/// <c>--name=value</c> и флаги <c>--flag</c>. Ошибки накапливаются в <see cref="Errors"/>.
/// </summary>
internal sealed class ArgMap
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Positional { get; } = new();
    public List<string> Errors { get; } = new();

    public bool Has(string name) => _options.ContainsKey(name);

    public string? Get(string name) => _options.TryGetValue(name, out var value) ? value : null;

    /// <summary>Разбирает args начиная с позиции <paramref name="start"/>.</summary>
    public static ArgMap Parse(string[] args, int start = 0)
    {
        var map = new ArgMap();
        var endOfOptions = false;

        for (var i = start; i < args.Length; i++)
        {
            var token = args[i] ?? string.Empty;

            if (endOfOptions)
            {
                map.Positional.Add(token);
                continue;
            }

            if (token == "--")
            {
                endOfOptions = true;
                continue;
            }

            if (token.StartsWith("--", StringComparison.Ordinal))
            {
                var body = token.Substring(2);
                if (body.Length == 0)
                {
                    map.Errors.Add("пустое имя параметра '--'");
                    continue;
                }

                string name;
                string? inlineValue = null;
                var eq = body.IndexOf('=');
                if (eq >= 0)
                {
                    name = body.Substring(0, eq).Trim();
                    inlineValue = body.Substring(eq + 1);
                }
                else
                {
                    name = body.Trim();
                }

                if (name.Length == 0)
                {
                    map.Errors.Add($"некорректный параметр '{token}'");
                    continue;
                }

                if (map._options.ContainsKey(name))
                {
                    map.Errors.Add($"параметр '--{name}' указан несколько раз");
                    continue;
                }

                if (inlineValue != null)
                {
                    map._options[name] = inlineValue;
                    continue;
                }

                // Значение: следующий токен, если он не начинается с "--".
                if (i + 1 < args.Length && args[i + 1] != null && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    map._options[name] = args[i + 1];
                    i++;
                }
                else
                {
                    map._options[name] = null;
                }

                continue;
            }

            if (token.StartsWith("-", StringComparison.Ordinal) && token.Length > 1)
            {
                map.Errors.Add($"неизвестный параметр '{token}' (ожидаются параметры вида --name)");
                continue;
            }

            map.Positional.Add(token);
        }

        return map;
    }

    /// <summary>Ручной «парсер» без исключений: ошибки пишутся в <see cref="Errors"/>.</summary>
    public bool RejectUnknown(params string[] allowed)
    {
        foreach (var name in _options.Keys)
        {
            if (!Contains(allowed, name))
            {
                Errors.Add($"неизвестный параметр '--{name}'");
            }
        }

        return Errors.Count == 0;
    }

    /// <summary>Проверяет, что для флага не передано значение.</summary>
    public void ExpectFlag(string name)
    {
        if (_options.TryGetValue(name, out var value) && value != null)
        {
            Errors.Add($"параметр '--{name}' не принимает значение (получено '{value}')");
        }
    }

    public int? GetInt(string name, int min, int max)
    {
        if (!_options.TryGetValue(name, out var raw))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(raw) || !int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            Errors.Add($"параметр '--{name}': ожидается целое число, получено '{raw}'");
            return null;
        }

        if (value < min || value > max)
        {
            Errors.Add($"параметр '--{name}': допустимый диапазон {min}..{max}, получено {value}");
            return null;
        }

        return value;
    }

    public double? GetDouble(string name, double min, double max)
    {
        if (!_options.TryGetValue(name, out var raw))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(raw) ||
            !double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            double.IsNaN(value) || double.IsInfinity(value))
        {
            Errors.Add($"параметр '--{name}': ожидается число, получено '{raw}'");
            return null;
        }

        if (value < min || value > max)
        {
            Errors.Add($"параметр '--{name}': допустимый диапазон {min}..{max}, получено {value.ToString(CultureInfo.InvariantCulture)}");
            return null;
        }

        return value;
    }

    public string? GetString(string name)
    {
        if (!_options.TryGetValue(name, out var raw))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            Errors.Add($"параметр '--{name}': требуется значение");
            return null;
        }

        return raw;
    }

    private static bool Contains(string[] allowed, string name)
    {
        foreach (var item in allowed)
        {
            if (string.Equals(item, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
