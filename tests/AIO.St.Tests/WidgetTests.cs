using System.Globalization;
using System.IO;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using Xunit;

namespace AIO.St.Tests;

public class WidgetTests
{
    private static SensorItem S(string hw, string name, SensorKind kind, double value, string unit) =>
        new() { Hardware = hw, Name = name, Kind = kind, Value = value, Unit = unit };

    private static List<SensorItem> TypicalSensors()
    {
        const string cpu = "Intel Core i7-14700F";
        const string gpu = "NVIDIA GeForce RTX 5060";
        const string board = "ASUS PRIME B760";
        const string mem = "Generic Memory";
        return new List<SensorItem>
        {
            S(cpu, "CPU Package", SensorKind.Temperature, 52, "°C"),
            S(cpu, "CPU Core #1", SensorKind.Temperature, 48, "°C"),
            S(cpu, "CPU Core #1 Distance to TjMax", SensorKind.Temperature, 48, "°C"),
            S(cpu, "CPU Total", SensorKind.Load, 23, "%"),
            S(cpu, "CPU Core #1", SensorKind.Load, 31, "%"),
            S(cpu, "CPU Core #1", SensorKind.Clock, 4200, "MHz"),
            S(cpu, "CPU Core #2", SensorKind.Clock, 4500, "MHz"),
            S(gpu, "GPU Core", SensorKind.Temperature, 41, "°C"),
            S(gpu, "GPU Hot Spot", SensorKind.Temperature, 45, "°C"),
            S(gpu, "GPU Core", SensorKind.Load, 12, "%"),
            S(gpu, "GPU Bus", SensorKind.Load, 100, "%"),
            S(gpu, "GPU Core", SensorKind.Clock, 2500, "MHz"),
            S(board, "Temperature #1", SensorKind.Temperature, 35, "°C"),
            S(board, "Fan #1", SensorKind.Fan, 1200, "RPM"),
            S(board, "CPU Vcore", SensorKind.Voltage, 1.21, "V"),
            S(mem, "Memory", SensorKind.Load, 37, "%"),
        };
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(40, 40)]
    [InlineData(100, 100)]
    [InlineData(120, 100)]
    public void Opacity_Clamps_To_0_100(int input, int expected)
    {
        Assert.Equal(expected, AppSettings.ClampWidgetOpacity(input));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 255)]
    [InlineData(80, 204)]
    [InlineData(50, 128)]
    [InlineData(1, 3)]
    public void Opacity_To_Alpha(int opacity, int expectedAlpha)
    {
        Assert.Equal((byte)expectedAlpha, AppSettings.WidgetOpacityToAlpha(opacity));
    }

    [Theory]
    [InlineData("#8fd3ff", "#8FD3FF")]
    [InlineData("ff6b6b", "#FF6B6B")]
    [InlineData("#abc", "#AABBCC")]
    [InlineData("nope", "#FFFFFF")]
    [InlineData(null, "#FFFFFF")]
    [InlineData("", "#FFFFFF")]
    public void TextColor_Normalizes_And_Falls_Back(string? input, string expected)
    {
        Assert.Equal(expected, AppSettings.NormalizeWidgetTextColor(input));
    }

    [Fact]
    public void NormalizeWidgetItems_Accepts_Sensor_Ids_And_Legacy_Preserves_Case_And_Order()
    {
        string csv = "  NVIDIA GeForce RTX 5060|GPU Core|Load , cputemp , Intel Core i7-14700F|CPU Package , nvidia geforce rtx 5060|gpu core|load, bad, ";

        string normalized = AppSettings.NormalizeWidgetItems(csv);

        Assert.Equal("NVIDIA GeForce RTX 5060|GPU Core|Load,cputemp,Intel Core i7-14700F|CPU Package", normalized);
    }

    [Fact]
    public void ParseTokens_Limits_To_12()
    {
        var parts = Enumerable.Range(1, 20).Select(i => $"HW|Sensor {i}").ToArray();

        var tokens = WidgetSensors.ParseTokens(string.Join(",", parts));
        string normalized = AppSettings.NormalizeWidgetItems(string.Join(",", parts));

        Assert.Equal(12, tokens.Count);
        Assert.Equal("HW|Sensor 1", tokens[0]);
        Assert.Equal("HW|Sensor 12", tokens[11]);
        Assert.Equal(12, normalized.Split(',').Length);
    }

    [Fact]
    public void ParseTokens_Null_Keeps_Default_In_Normalize_But_Empty_Is_Empty()
    {
        Assert.Equal(AppSettings.DefaultWidgetItems, AppSettings.NormalizeWidgetItems(null));
        Assert.Equal(string.Empty, AppSettings.NormalizeWidgetItems(""));
    }

    [Fact]
    public void FormatValue_Uses_Unit()
    {
        var inv = CultureInfo.InvariantCulture;
        Assert.Equal("45 %", WidgetSensors.FormatValue(S("hw", "n", SensorKind.Load, 45.4, "%"), "ГГц", inv));
        Assert.Equal("52°", WidgetSensors.FormatValue(S("hw", "n", SensorKind.Temperature, 51.6, "°C"), "ГГц", inv));
        Assert.Equal("4.2 ГГц", WidgetSensors.FormatValue(S("hw", "n", SensorKind.Clock, 4200, "MHz"), "ГГц", inv));
        Assert.Equal("4.2 GHz", WidgetSensors.FormatValue(S("hw", "n", SensorKind.Clock, 4200, "MHz"), "GHz", inv));
        Assert.Equal("800 MHz", WidgetSensors.FormatValue(S("hw", "n", SensorKind.Clock, 800, "MHz"), "ГГц", inv));
        Assert.Equal("12.12 V", WidgetSensors.FormatValue(S("hw", "n", SensorKind.Voltage, 12.12, "V"), "ГГц", inv));
        Assert.Equal("65.2 W", WidgetSensors.FormatValue(S("hw", "n", SensorKind.Power, 65.2, "W"), "ГГц", inv));
        Assert.Equal("1200 RPM", WidgetSensors.FormatValue(S("hw", "n", SensorKind.Fan, 1200, "RPM"), "ГГц", inv));
        Assert.Equal("—", WidgetSensors.FormatValue(null, "ГГц", inv));
        Assert.Equal("—", WidgetSensors.FormatValue(S("hw", "n", SensorKind.Load, double.NaN, "%"), "ГГц", inv));
    }

    [Fact]
    public void Catalog_Builds_Hw_Name_Ids_And_Disambiguates_Same_Name_Different_Kinds()
    {
        var sensors = TypicalSensors();

        var catalog = WidgetSensors.BuildCatalog(sensors);

        Assert.Contains(catalog, c => c.Id == "Intel Core i7-14700F|CPU Package" && c.Kind == SensorKind.Temperature);
        Assert.Contains(catalog, c => c.Id == "NVIDIA GeForce RTX 5060|GPU Core|Temperature");
        Assert.Contains(catalog, c => c.Id == "NVIDIA GeForce RTX 5060|GPU Core|Load");
        Assert.Contains(catalog, c => c.Id == "NVIDIA GeForce RTX 5060|GPU Core|Clock");
        // CPU Core #1 is reused for Temperature, Load and Clock too.
        Assert.Contains(catalog, c => c.Id == "Intel Core i7-14700F|CPU Core #1|Temperature");
        Assert.Equal(catalog.Count, catalog.Select(c => c.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // Duplicate hardware/name/kind entries collapse into one id.
        Assert.DoesNotContain(catalog, c => c.Id.Contains("GPU Bus") && c.Id.Contains("Load") && c.Kind != SensorKind.Load);
    }

    [Fact]
    public void FindReading_Resolves_ById_And_Kind_And_Missing_Returns_Null()
    {
        var sensors = TypicalSensors();

        var load = WidgetSensors.FindReading(sensors, "NVIDIA GeForce RTX 5060|GPU Core|Load");
        var temp = WidgetSensors.FindReading(sensors, "NVIDIA GeForce RTX 5060|GPU Core|Temperature");
        var twoPart = WidgetSensors.FindReading(sensors, "Intel Core i7-14700F|CPU Package");

        Assert.NotNull(load);
        Assert.Equal(12, load!.Value);
        Assert.NotNull(temp);
        Assert.Equal(41, temp!.Value);
        Assert.NotNull(twoPart);
        Assert.Equal(52, twoPart!.Value);
        Assert.Null(WidgetSensors.FindReading(sensors, "HW|Missing"));
        Assert.Null(WidgetSensors.FindReading(sensors, "bad-token"));
    }

    [Fact]
    public void Legacy_Keys_Map_To_Real_Sensors()
    {
        var sensors = TypicalSensors();

        Assert.Equal("Intel Core i7-14700F|CPU Package", WidgetSensors.IdFor(WidgetSensors.ResolveLegacy("cputemp", sensors)!, sensors));
        Assert.Equal("Intel Core i7-14700F|CPU Total", WidgetSensors.IdFor(WidgetSensors.ResolveLegacy("cpuload", sensors)!, sensors));
        Assert.Equal("NVIDIA GeForce RTX 5060|GPU Hot Spot", WidgetSensors.IdFor(WidgetSensors.ResolveLegacy("gputemp", sensors)!, sensors));
        Assert.Equal("NVIDIA GeForce RTX 5060|GPU Core|Load", WidgetSensors.IdFor(WidgetSensors.ResolveLegacy("gpuload", sensors)!, sensors));
        Assert.Equal("Generic Memory|Memory", WidgetSensors.IdFor(WidgetSensors.ResolveLegacy("ram", sensors)!, sensors));
        Assert.Equal("Intel Core i7-14700F|CPU Core #2", WidgetSensors.IdFor(WidgetSensors.ResolveLegacy("cpufreq", sensors)!, sensors));
    }

    [Fact]
    public void Legacy_CpuTemp_Skips_Distance_To_TjMax_And_Prefers_Package()
    {
        var sensorOnlyDistance = new List<SensorItem>
        {
            S("Intel CPU", "CPU Package Distance to TjMax", SensorKind.Temperature, 48, "°C"),
            S("Intel CPU", "CPU Core #1", SensorKind.Temperature, 55, "°C"),
        };
        var mapped = WidgetSensors.ResolveLegacy("cputemp", sensorOnlyDistance);

        Assert.NotNull(mapped);
        Assert.Equal("CPU Core #1", mapped!.Name);
    }

    [Fact]
    public void ResolveItems_Maps_Old_Widget_Json_Metrics_To_Sensor_Ids()
    {
        var sensors = TypicalSensors();

        string resolved = WidgetSensors.ResolveItems("cputemp,cpuload,gputemp,gpuload", sensors);

        var tokens = WidgetSensors.ParseTokens(resolved);
        Assert.Equal(4, tokens.Count);
        Assert.Contains("Intel Core i7-14700F|CPU Package", tokens);
        Assert.Contains("Intel Core i7-14700F|CPU Total", tokens);
        Assert.Contains("NVIDIA GeForce RTX 5060|GPU Hot Spot", tokens);
        Assert.Contains("NVIDIA GeForce RTX 5060|GPU Core|Load", tokens);
        Assert.DoesNotContain(tokens, t => WidgetSensors.IsLegacyToken(t));
    }

    [Fact]
    public void ResolveItems_Empty_Becomes_Default_Four_Sensors()
    {
        var sensors = TypicalSensors();

        string resolved = WidgetSensors.ResolveItems("", sensors);

        var tokens = WidgetSensors.ParseTokens(resolved);
        Assert.Equal(4, tokens.Count);
        Assert.Contains("Intel Core i7-14700F|CPU Package", tokens);
        Assert.Contains("Intel Core i7-14700F|CPU Total", tokens);
        Assert.Contains("NVIDIA GeForce RTX 5060|GPU Hot Spot", tokens);
        Assert.Contains("NVIDIA GeForce RTX 5060|GPU Core|Load", tokens);
    }

    [Fact]
    public void ResolveItems_Unmatched_Legacy_Falls_Back_To_Default_Sensors()
    {
        // GPU only: legacy cputemp cannot be matched → default 4 attempts resolve the two GPU ones.
        var gpuOnly = new List<SensorItem>
        {
            S("NVIDIA GeForce RTX 5060", "GPU Core", SensorKind.Temperature, 41, "°C"),
            S("NVIDIA GeForce RTX 5060", "GPU Core", SensorKind.Load, 12, "%"),
        };

        string resolved = WidgetSensors.ResolveItems("cputemp", gpuOnly);
        var tokens = WidgetSensors.ParseTokens(resolved);

        Assert.Equal(2, tokens.Count);
        Assert.Contains("NVIDIA GeForce RTX 5060|GPU Core|Temperature", tokens);
        Assert.Contains("NVIDIA GeForce RTX 5060|GPU Core|Load", tokens);
    }

    [Fact]
    public void ResolveItems_Canonicalizes_Explicit_Id_With_Kind_When_Name_Is_Unique()
    {
        var sensors = TypicalSensors();

        string resolved = WidgetSensors.ResolveItems("Intel Core i7-14700F|CPU Package|Temperature", sensors);

        Assert.Equal("Intel Core i7-14700F|CPU Package", resolved);
        // A colliding name keeps the kind suffix.
        string load = WidgetSensors.ResolveItems("NVIDIA GeForce RTX 5060|GPU Core|Load", sensors);
        Assert.Equal("NVIDIA GeForce RTX 5060|GPU Core|Load", load);
    }

    [Fact]
    public void ResolveItems_Keeps_Explicit_Sensor_Ids_And_Limits_To_12()
    {
        var sensors = TypicalSensors();
        var ids = sensors.Select(s => WidgetSensors.IdFor(s, sensors)).Distinct().Take(15).ToList();

        string resolved = WidgetSensors.ResolveItems(string.Join(",", ids), sensors);

        Assert.Equal(12, WidgetSensors.ParseTokens(resolved).Count);
        Assert.Contains(ids[0], WidgetSensors.ParseTokens(resolved));
    }

    [Fact]
    public void LoadWidgetSettings_Defaults_Empty_And_Migrates_Old_File()
    {
        string path = Path.Combine(AppPaths.LogDir, "widget.json");
        bool existed = File.Exists(path);
        string? backup = existed ? File.ReadAllText(path) : null;
        var oldEnabled = AppSettings.WidgetEnabled;
        var oldX = AppSettings.WidgetX;
        var oldY = AppSettings.WidgetY;
        var oldItems = AppSettings.WidgetItems;
        var oldScale = AppSettings.WidgetScale;
        var oldOpacity = AppSettings.WidgetOpacity;
        var oldColor = AppSettings.WidgetTextColor;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            // Old v1.0.0 widget.json: legacy metrics, opacity 40, no TextColor.
            File.WriteAllText(path, "{\"Enabled\":true,\"X\":10,\"Y\":20,\"Items\":\"cputemp,cpuload\",\"Scale\":1.0,\"Opacity\":40}");
            AppSettings.LoadWidgetSettings();

            Assert.True(AppSettings.WidgetEnabled);
            Assert.Equal(10, AppSettings.WidgetX);
            Assert.Equal(20, AppSettings.WidgetY);
            Assert.Equal("cputemp,cpuload", AppSettings.WidgetItems);
            Assert.Equal(40, AppSettings.WidgetOpacity);
            Assert.Equal("#FFFFFF", AppSettings.WidgetTextColor);

            // Empty Items → default set; opacity clamped to 0..100; color normalized.
            File.WriteAllText(path, "{\"Enabled\":false,\"Items\":\"\",\"Opacity\":0,\"TextColor\":\"#8fd3ff\"}");
            AppSettings.LoadWidgetSettings();

            Assert.Equal(AppSettings.DefaultWidgetItems, AppSettings.WidgetItems);
            Assert.Equal(0, AppSettings.WidgetOpacity);
            Assert.Equal("#8FD3FF", AppSettings.WidgetTextColor);

            // Missing Items + out-of-range opacity.
            File.WriteAllText(path, "{\"Enabled\":false,\"Opacity\":500}");
            AppSettings.LoadWidgetSettings();

            Assert.Equal(AppSettings.DefaultWidgetItems, AppSettings.WidgetItems);
            Assert.Equal(100, AppSettings.WidgetOpacity);
            Assert.Equal("#FFFFFF", AppSettings.WidgetTextColor);
        }
        finally
        {
            AppSettings.WidgetEnabled = oldEnabled;
            AppSettings.WidgetX = oldX;
            AppSettings.WidgetY = oldY;
            AppSettings.WidgetItems = oldItems;
            AppSettings.WidgetScale = oldScale;
            AppSettings.WidgetOpacity = oldOpacity;
            AppSettings.WidgetTextColor = oldColor;
            try
            {
                if (existed) File.WriteAllText(path, backup!);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch { }
        }
    }
}
