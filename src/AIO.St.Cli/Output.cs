using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AIO.St.Cli;

/// <summary>Вспомогательные функции вывода: таблицы и форматирование чисел.</summary>
internal static class Output
{
    public static string Num(double value, string format = "0.###")
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "-";
        }

        return value.ToString(format, CultureInfo.InvariantCulture);
    }

    public static string Text(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "-" : value.Trim();
    }

    /// <summary>Печатает простую текстовую таблицу с выравниванием по ширине колонок.</summary>
    public static void Table(string[] headers, IReadOnlyList<string[]> rows)
    {
        if (headers.Length == 0)
        {
            return;
        }

        var widths = new int[headers.Length];
        for (var i = 0; i < headers.Length; i++)
        {
            widths[i] = headers[i].Length;
        }

        foreach (var row in rows)
        {
            for (var i = 0; i < widths.Length && i < row.Length; i++)
            {
                if (row[i] != null && row[i].Length > widths[i])
                {
                    widths[i] = row[i].Length;
                }
            }
        }

        var sb = new StringBuilder();
        AppendRow(sb, headers, widths);
        sb.AppendLine();
        foreach (var row in rows)
        {
            AppendRow(sb, row, widths);
            sb.AppendLine();
        }

        Console.Out.Write(sb.ToString());
    }

    private static void AppendRow(StringBuilder sb, string[] cells, int[] widths)
    {
        for (var i = 0; i < widths.Length; i++)
        {
            var cell = i < cells.Length ? cells[i] ?? string.Empty : string.Empty;
            sb.Append(cell.PadRight(widths[i]));
            if (i < widths.Length - 1)
            {
                sb.Append("  ");
            }
        }
    }
}
