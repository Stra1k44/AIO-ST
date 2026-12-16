using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AIO.St.Cli;

/// <summary>Общие коды возврата и вывод ошибок.</summary>
internal static class Cli
{
    public const int Ok = 0;
    public const int ArgError = 1;
    public const int RuntimeError = 2;

    public static int Fail(int code, string message)
    {
        Console.Error.WriteLine("ERR: " + message);
        return code;
    }

    public static int UsageError(ArgMap map)
    {
        var message = map.Errors.Count > 0 ? string.Join("; ", map.Errors) : "ошибка аргументов";
        return Fail(ArgError, message + Environment.NewLine + "Подсказка: aio-st help");
    }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string ToJson(object value)
    {
        return JsonSerializer.Serialize(value, JsonOptions);
    }
}
