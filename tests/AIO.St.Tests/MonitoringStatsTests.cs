using System;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class MonitoringStatsTests
{
    [Fact]
    public void Average_Is_Sum_Divided_By_Count()
    {
        var stats = new MonitoringStats();
        stats.Add(10);
        stats.Add(20);
        stats.Add(30);

        Assert.Equal(3, stats.Count);
        Assert.Equal(60, stats.Sum, 6);
        Assert.Equal(20, stats.Average, 6);
        Assert.Equal(10, stats.Min, 6);
        Assert.Equal(30, stats.Max, 6);
    }

    [Fact]
    public void Average_Is_Zero_When_Empty()
    {
        var stats = new MonitoringStats();
        Assert.Equal(0, stats.Average, 6);
        Assert.Equal(0, stats.Count);
        Assert.Equal(0, stats.Min, 6);
        Assert.Equal(0, stats.Max, 6);
    }

    [Fact]
    public void Add_Ignores_NaN_And_Infinity()
    {
        var stats = new MonitoringStats();
        Assert.False(stats.Add(double.NaN));
        Assert.False(stats.Add(double.PositiveInfinity));
        Assert.False(stats.Add(double.NegativeInfinity));
        Assert.Equal(0, stats.Count);

        Assert.True(stats.Add(5));
        Assert.Equal(5, stats.Average, 6);
        Assert.Equal(5, stats.Min, 6);
        Assert.Equal(5, stats.Max, 6);
    }

    [Fact]
    public void Negative_Values_Track_Min_Max_And_Average()
    {
        var stats = new MonitoringStats();
        stats.Add(-10);
        stats.Add(10);
        stats.Add(0);

        Assert.Equal(-10, stats.Min, 6);
        Assert.Equal(10, stats.Max, 6);
        Assert.Equal(0, stats.Average, 6);
    }

    [Fact]
    public void Reset_Clears_All_Accumulators_And_Starts_Fresh()
    {
        var stats = new MonitoringStats();
        stats.Add(40);
        stats.Add(60);
        Assert.Equal(50, stats.Average, 6);

        stats.Reset();

        Assert.Equal(0, stats.Count);
        Assert.Equal(0, stats.Sum, 6);
        Assert.Equal(0, stats.Min, 6);
        Assert.Equal(0, stats.Max, 6);
        Assert.Equal(0, stats.Average, 6);

        stats.Add(8);
        Assert.Equal(1, stats.Count);
        Assert.Equal(8, stats.Min, 6);
        Assert.Equal(8, stats.Max, 6);
        Assert.Equal(8, stats.Average, 6);
    }

    [Theory]
    [InlineData("", "CPU", "CPU Package", true)]
    [InlineData("   ", "CPU", "CPU Package", true)]
    [InlineData("package", "CPU", "CPU Package", true)]
    [InlineData("PACKAGE", "CPU", "CPU Package", true)]
    [InlineData("cpu", "CPU", "CPU Package", true)]
    [InlineData("gpu", "CPU", "CPU Package", false)]
    [InlineData("core", "GPU", "GPU Core", true)]
    public void Filter_Matches_Hardware_Or_Name_CaseInsensitive(string query, string hardware, string name, bool expected)
    {
        Assert.Equal(expected, MonitorFilter.Matches(hardware, name, query));
    }

    [Fact]
    public void Filter_Handles_Null_Inputs()
    {
        Assert.True(MonitorFilter.Matches(null, null, null));
        Assert.True(MonitorFilter.Matches(null, null, ""));
        Assert.False(MonitorFilter.Matches(null, null, "x"));
        Assert.True(MonitorFilter.Matches(null, "Disk", "disk"));
    }

    [Fact]
    public void CountText_Shows_Total_And_Shown_When_Filtered()
    {
        var plain = MonitorFilter.CountText(12, 3, false, "Датчиков: {0}", "Датчиков: {0} (показано {1})");
        Assert.Equal("Датчиков: 12", plain);

        var filtered = MonitorFilter.CountText(12, 3, true, "Датчиков: {0}", "Датчиков: {0} (показано {1})");
        Assert.Equal("Датчиков: 12 (показано 3)", filtered);

        var en = MonitorFilter.CountText(5, 5, true, "Sensors: {0}", "Sensors: {0} (shown {1})");
        Assert.Equal("Sensors: 5 (shown 5)", en);
    }

    [Fact]
    public void Csv_Header_Matches_Spec()
    {
        Assert.Equal("Дата/Время;Устройство;Датчик;Значение;Ед.;Мин;Макс;Среднее", MonitorCsv.AutoHeader);
    }

    [Fact]
    public void Csv_Line_Formats_All_Columns_With_Invariant_Decimal_Point()
    {
        var time = new DateTime(2026, 12, 23, 14, 5, 12);
        var line = MonitorCsv.Line(time, "CPU", "CPU Package", 42.126, "°C", 35.5, 81.2, 56.789);

        Assert.Equal("2026-12-23 14:05:12;CPU;CPU Package;42.13;°C;35.5;81.2;56.79", line);
    }

    [Fact]
    public void Csv_Line_Escapes_Semicolons_And_Quotes()
    {
        var time = new DateTime(2026, 1, 2, 3, 4, 5);
        var line = MonitorCsv.Line(time, "Board;rev \"A\"", "Fan; 1", 1, "rpm", 0, 2, 1);

        Assert.Equal("2026-01-02 03:04:05;\"Board;rev \"\"A\"\"\";\"Fan; 1\";1;rpm;0;2;1", line);
    }

    [Fact]
    public void Csv_Line_Handles_NonFinite_Values_As_Empty()
    {
        var time = new DateTime(2026, 1, 2, 3, 4, 5);
        var line = MonitorCsv.Line(time, "CPU", "Bad", double.NaN, "", double.PositiveInfinity, 5, double.NaN);

        Assert.Equal("2026-01-02 03:04:05;CPU;Bad;;;;5;", line);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1.5, "1.5")]
    [InlineData(1.234, "1.23")]
    [InlineData(12.999, "13")]
    [InlineData(double.NaN, "")]
    public void FormatNumber_Uses_Two_Decimals_Max(double value, string expected)
    {
        Assert.Equal(expected, MonitorCsv.FormatNumber(value));
    }
}
