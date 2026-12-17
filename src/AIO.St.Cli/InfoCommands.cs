using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using AIO.St.Core.Models;
using AIO.St.Core.Services;

namespace AIO.St.Cli;

/// <summary>Команды чтения данных: info, sensors, smart, events.</summary>
internal static class InfoCommands
{
    public static int RunInfo()
    {
        IHardwareCollector collector = new HardwareCollector();
        var hw = collector.Collect();
        if (hw == null)
        {
            Console.WriteLine("Информация о железе недоступна.");
            return Cli.Ok;
        }

        Console.WriteLine("AIO-ST — информация о системе");
        Console.WriteLine("-------------------------------");
        Console.WriteLine($"Плата:   {Output.Text(hw.BoardManufacturer)} {Output.Text(hw.BoardProduct)}");
        Console.WriteLine($"BIOS:    {Output.Text(hw.BiosVersion)} ({Output.Text(hw.BiosDate)})");
        Console.WriteLine($"CPU:     {Output.Text(hw.CpuName)} — {hw.CpuCores} ядер / {hw.CpuThreads} потоков");
        Console.WriteLine($"ОЗУ:     {Output.Num(hw.RamTotalGb, "0.##")} GB");
        Console.WriteLine($"Модули:  {Output.Text(hw.RamModules)}");
        Console.WriteLine($"Диски:   {Output.Text(hw.Disks)}");
        Console.WriteLine($"GPU:     {Output.Text(hw.Gpus)}");
        Console.WriteLine($"ОС:      {Output.Text(hw.OsCaption)} (build {Output.Text(hw.OsBuild)})");
        Console.WriteLine($"Хост:    {Output.Text(hw.HostName)}");
        return Cli.Ok;
    }

    public static int RunSensors(string[] args, int start)
    {
        var map = ArgMap.Parse(args, start);
        map.RejectUnknown("json");
        map.ExpectFlag("json");
        if (map.Positional.Count > 0)
        {
            map.Errors.Add($"лишний аргумент '{map.Positional[0]}'");
        }

        if (map.Errors.Count > 0)
        {
            return Cli.UsageError(map);
        }

        var json = map.Has("json");

        // Сервис датчиков может не отдать значения с первого опроса: пробуем ещё раз.
        IReadOnlyList<SensorItem> items;
        using (var sensors = new SensorService())
        {
            try
            {
                sensors.Open();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("WARN: не удалось открыть датчики: " + ex.Message);
            }

            TryUpdate(sensors);
            items = sensors.GetAll() ?? Array.Empty<SensorItem>();
            if (items.Count == 0)
            {
                Thread.Sleep(500);
                TryUpdate(sensors);
                items = sensors.GetAll() ?? Array.Empty<SensorItem>();
            }
        }

        if (items.Count == 0)
        {
            if (json)
            {
                Console.WriteLine("[]");
            }
            else
            {
                Console.WriteLine("Датчики недоступны (нет данных; возможно, требуются права администратора).");
            }

            return Cli.Ok;
        }

        items = items.OrderBy(s => s.Hardware, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Kind)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (json)
        {
            var payload = items.Select(s => new Dictionary<string, object?>
            {
                ["hardware"] = s.Hardware,
                ["kind"] = s.Kind.ToString(),
                ["name"] = s.Name,
                ["value"] = Math.Round(s.Value, 3),
                ["unit"] = s.Unit,
                ["min"] = Math.Round(s.Min, 3),
                ["max"] = Math.Round(s.Max, 3),
            }).ToList();
            Console.WriteLine(Cli.ToJson(payload));
            return Cli.Ok;
        }

        Console.WriteLine($"Датчиков: {items.Count}");
        var rows = items.Select(s => new[]
        {
            Output.Text(s.Hardware),
            s.Kind.ToString(),
            Output.Text(s.Name),
            Output.Num(s.Value, "0.###"),
            Output.Text(s.Unit),
            Output.Num(s.Min, "0.##"),
            Output.Num(s.Max, "0.##"),
        }).ToList();

        Output.Table(new[] { "Hardware", "Kind", "Name", "Value", "Unit", "Min", "Max" }, rows);
        return Cli.Ok;
    }

    private static void TryUpdate(ISensorService sensors)
    {
        try
        {
            sensors.Update();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("WARN: ошибка обновления датчиков: " + ex.Message);
        }
    }

    public static int RunSmart(string[] args, int start)
    {
        var map = ArgMap.Parse(args, start);
        map.RejectUnknown();
        if (map.Positional.Count > 0)
        {
            map.Errors.Add($"лишний аргумент '{map.Positional[0]}'");
        }

        if (map.Errors.Count > 0)
        {
            return Cli.UsageError(map);
        }

        ISmartService service = new SmartService();
        var list = service.Collect() ?? new List<SmartInfo>();
        if (list.Count == 0)
        {
            Console.WriteLine("SMART: данные недоступны (нужны права администратора или накопители не поддерживают SMART).");
            return Cli.Ok;
        }

        Console.WriteLine($"Накопителей: {list.Count}");
        var rows = list.Select(s => new[]
        {
            Output.Text(s.Model),
            Output.Text(s.MediaType),
            s.SizeGb.ToString(CultureInfo.InvariantCulture),
            Output.Text(s.Health),
            s.Wear < 0 ? "—" : s.Wear.ToString(CultureInfo.InvariantCulture) + "%",
            s.PowerOnHours < 0 ? "—" : s.PowerOnHours.ToString(CultureInfo.InvariantCulture),
            $"{(s.ReadErrors < 0 ? "—" : s.ReadErrors.ToString(CultureInfo.InvariantCulture))}/{(s.WriteErrors < 0 ? "—" : s.WriteErrors.ToString(CultureInfo.InvariantCulture))}",
            s.TemperatureC.ToString(CultureInfo.InvariantCulture) + "°C",
        }).ToList();

        Output.Table(new[] { "Модель", "Тип", "GB", "Здоровье", "Износ", "Часы", "Ош. R/W", "Темп." }, rows);
        return Cli.Ok;
    }

    public static int RunEvents(string[] args, int start)
    {
        var map = ArgMap.Parse(args, start);
        map.RejectUnknown("days");
        var days = map.GetInt("days", 1, 3650) ?? 7;
        if (map.Positional.Count > 0)
        {
            map.Errors.Add($"лишний аргумент '{map.Positional[0]}'");
        }

        if (map.Errors.Count > 0)
        {
            return Cli.UsageError(map);
        }

        IEventLogService service = new EventLogService();
        var summary = service.Collect(days);
        if (summary == null)
        {
            Console.WriteLine("Журнал событий недоступен.");
            return Cli.Ok;
        }

        Console.WriteLine($"События за {days} дн.: ошибок {summary.TotalErrors}, предупреждений {summary.TotalWarnings}");

        var providers = summary.TopProviders ?? new List<string>();
        if (providers.Count > 0)
        {
            Console.WriteLine("Топ провайдеров: " + string.Join(", ", providers));
        }

        var items = summary.Items ?? new List<EventItem>();
        if (items.Count == 0)
        {
            Console.WriteLine("Записей нет.");
            return Cli.Ok;
        }

        Console.WriteLine();
        var rows = items.Select(e => new[]
        {
            e.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            LevelName(e.Level),
            Output.Text(e.Provider),
            e.Id.ToString(CultureInfo.InvariantCulture),
            Shorten(e.Message, 80),
        }).ToList();

        Output.Table(new[] { "Время", "Уровень", "Провайдер", "ID", "Сообщение" }, rows);
        return Cli.Ok;
    }

    private static string LevelName(int level) => level switch
    {
        1 => "Error",
        2 => "Critical",
        3 => "Warning",
        4 => "Info",
        _ => level.ToString(CultureInfo.InvariantCulture),
    };

    private static string Shorten(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "-";
        }

        var single = text.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
        while (single.Contains("  ", StringComparison.Ordinal))
        {
            single = single.Replace("  ", " ", StringComparison.Ordinal);
        }

        return single.Length <= max ? single : single.Substring(0, max - 1) + "…";
    }
}
