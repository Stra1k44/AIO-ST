using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AIO.St.Core.Services;

/// <summary>
/// Cumulative per-sensor statistics since app start or the last reset (HWiNFO-style average).
/// Non-finite samples (NaN/Infinity) are ignored.
/// </summary>
public sealed class MonitoringStats
{
    public int Count { get; private set; }
    public double Sum { get; private set; }
    public double Min { get; private set; }
    public double Max { get; private set; }

    /// <summary>Arithmetic mean of all accepted samples, 0 when there are none.</summary>
    public double Average => Count == 0 ? 0 : Sum / Count;

    /// <summary>Adds a sample; returns false when the value is NaN/Infinity.</summary>
    public bool Add(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return false;
        if (Count == 0)
        {
            Min = value;
            Max = value;
        }
        else
        {
            if (value < Min) Min = value;
            if (value > Max) Max = value;
        }
        Sum += value;
        Count++;
        return true;
    }

    /// <summary>Clears all accumulators (Min/Max/Average/Count -> 0).</summary>
    public void Reset()
    {
        Count = 0;
        Sum = 0;
        Min = 0;
        Max = 0;
    }
}

/// <summary>Pure sensor-table filter (case-insensitive substring over Hardware or Name).</summary>
public static class MonitorFilter
{
    public static bool Matches(string? hardware, string? name, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var q = query.Trim();
        return (hardware?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
            || (name?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    /// <summary>"Датчиков: N (показано M)" when filtering, plain "Датчиков: N" otherwise.</summary>
    public static string CountText(int total, int shown, bool filtered, string plainFormat, string filteredFormat)
        => filtered
            ? string.Format(CultureInfo.InvariantCulture, filteredFormat, total, shown)
            : string.Format(CultureInfo.InvariantCulture, plainFormat, total);
}

/// <summary>Pure line formatting for the auto-written monitoring CSV (monitor-auto-*.csv).</summary>
public static class MonitorCsv
{
    public const string AutoHeader = "Дата/Время;Устройство;Датчик;Значение;Ед.;Мин;Макс;Среднее";

    public static string FormatNumber(double value)
        => double.IsNaN(value) || double.IsInfinity(value)
            ? string.Empty
            : value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string Field(string? value)
    {
        var s = value ?? string.Empty;
        if (s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) < 0) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    public static string Line(DateTime time, string? hardware, string? name, double value, string? unit,
        double min, double max, double average)
    {
        var sb = new StringBuilder();
        sb.Append(Field(time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).Append(';')
          .Append(Field(hardware)).Append(';')
          .Append(Field(name)).Append(';')
          .Append(FormatNumber(value)).Append(';')
          .Append(Field(unit)).Append(';')
          .Append(FormatNumber(min)).Append(';')
          .Append(FormatNumber(max)).Append(';')
          .Append(FormatNumber(average));
        return sb.ToString();
    }
}
