using AIO.St.App.Controls;
using Xunit;

namespace AIO.St.Tests;

public class ChartAxisTests
{
    private static readonly DateTime T0 = new(2026, 12, 21, 13, 24, 40, DateTimeKind.Local);

    [Fact]
    public void Flat_Voltage_Zooms_In_Instead_Of_Fixed_0_20()
    {
        // +12V at 12.4 V with no visible changes: old code produced 0..20 and a straight line.
        var axis = ChartAxis.ComputeAuto(12.4, 12.4);

        Assert.True(axis.Min < 12.4);
        Assert.True(axis.Max > 12.4);
        Assert.True(axis.Max - axis.Min < 3.0, $"domain too wide: {axis.Min}..{axis.Max}");
        Assert.InRange(axis.Ticks.Count, 4, 6);
        Assert.Equal(axis.Min, axis.Ticks[0], 6);
        Assert.Equal(axis.Max, axis.Ticks[^1], 6);
    }

    [Fact]
    public void Tiny_Voltage_Variation_Is_Widened_Around_Center()
    {
        // 12.38..12.42 — variation is < 2% of the value, must still be visible.
        var axis = ChartAxis.ComputeAuto(12.38, 12.42);

        Assert.True(axis.Min < 12.38);
        Assert.True(axis.Max > 12.42);
        Assert.True(axis.Max - axis.Min < 3.0);
        Assert.InRange(axis.Ticks.Count, 4, 6);
    }

    [Fact]
    public void Normal_Range_Gets_Padding_And_Nice_Ticks()
    {
        var axis = ChartAxis.ComputeAuto(12.0, 12.8);

        Assert.True(axis.Min <= 12.0);
        Assert.True(axis.Max >= 12.8);
        int divisions = axis.Ticks.Count - 1;
        Assert.InRange(divisions, 3, 5);
        AssertNiceStep(axis.Step);
        for (int i = 1; i < axis.Ticks.Count; i++)
            Assert.Equal(axis.Step, axis.Ticks[i] - axis.Ticks[i - 1], 6);
    }

    [Fact]
    public void Temperature_Range_Is_Auto_Scaled_Not_Fixed_0_100()
    {
        var axis = ChartAxis.ComputeAuto(45.0, 60.0);

        Assert.True(axis.Min <= 45.0);
        Assert.True(axis.Max >= 60.0);
        Assert.True(axis.Max - axis.Min < 40.0, $"domain too wide: {axis.Min}..{axis.Max}");
        Assert.InRange(axis.Ticks.Count - 1, 3, 5);
        AssertNiceStep(axis.Step);
    }

    [Fact]
    public void Zero_Based_Sensor_Keeps_0_100_Scale()
    {
        var axis = ChartAxis.ComputeZeroBased();

        Assert.Equal(0.0, axis.Min);
        Assert.Equal(100.0, axis.Max);
        Assert.Contains(0.0, axis.Ticks);
        Assert.Contains(100.0, axis.Ticks);
        Assert.InRange(axis.Ticks.Count - 1, 3, 5);
    }

    [Fact]
    public void Zero_Data_Produces_Valid_Non_Negative_Domain()
    {
        var axis = ChartAxis.ComputeAuto(0.0, 0.0);

        Assert.True(axis.Min >= 0);
        Assert.True(axis.Max > axis.Min);
        Assert.InRange(axis.Ticks.Count, 4, 6);
    }

    [Fact]
    public void Non_Finite_Input_Falls_Back_To_Default_Axis()
    {
        var axis = ChartAxis.ComputeAuto(double.NaN, double.PositiveInfinity);

        Assert.Equal(0.0, axis.Min);
        Assert.Equal(100.0, axis.Max);
    }

    [Theory]
    [InlineData(0.5, "12.5")]
    [InlineData(5, "40")]
    [InlineData(0.05, "0.05")]
    [InlineData(25, "75")]
    public void Tick_Labels_Are_Formatted_By_Step(double step, string expected)
    {
        double value = expected switch
        {
            "12.5" => 12.5,
            "40" => 40.0,
            "0.05" => 0.05,
            _ => 75.0
        };
        Assert.Equal(expected, ChartAxis.FormatTick(value, step));
    }

    [Fact]
    public void Time_Axis_Places_Points_By_Real_Time_Not_Index()
    {
        // 13:24:40 -> 13:24:41 -> 13:24:43 -> 13:24:44: gaps 1s, 2s, 1s.
        var times = new[]
        {
            T0,
            T0.AddSeconds(1),
            T0.AddSeconds(3),
            T0.AddSeconds(4)
        };
        var start = times[0];
        var end = times[^1];

        Assert.Equal(0.0, ChartAxis.MapTime(times[0], start, end), 6);
        Assert.Equal(0.25, ChartAxis.MapTime(times[1], start, end), 6);
        Assert.Equal(0.75, ChartAxis.MapTime(times[2], start, end), 6);
        Assert.Equal(1.0, ChartAxis.MapTime(times[3], start, end), 6);

        // Equal index spacing would put the 3rd point at 2/3 — real time puts it at 3/4.
        Assert.NotEqual(2.0 / 3.0, ChartAxis.MapTime(times[2], start, end), 3);
    }

    [Fact]
    public void Time_Mapping_Guards_Degenerate_Span()
    {
        Assert.Equal(0.0, ChartAxis.MapTime(T0, T0, T0));
        Assert.Equal(0.0, ChartAxis.MapTime(T0.AddSeconds(5), T0, T0));
    }

    [Fact]
    public void Time_Ticks_Use_Equal_Real_Time_Intervals()
    {
        var end = T0.AddSeconds(4);
        var ticks = ChartAxis.TimeTicks(T0, end, 4);

        Assert.Equal(4, ticks.Count);
        Assert.Equal(T0, ticks[0]);
        Assert.Equal(end, ticks[^1]);
        long span = (end - T0).Ticks;
        Assert.Equal(T0.AddTicks((long)Math.Round(span / 3.0)), ticks[1]);
        Assert.Equal(T0.AddTicks((long)Math.Round(span * 2.0 / 3.0)), ticks[2]);
    }

    [Fact]
    public void Date_Appears_In_Labels_When_History_Spans_More_Than_A_Day()
    {
        Assert.True(ChartAxis.NeedsDate(new DateTime(2026, 12, 20, 13, 8, 15), new DateTime(2026, 12, 21, 15, 18, 25)));
        Assert.True(ChartAxis.NeedsDate(new DateTime(2026, 12, 20, 23, 50, 0), new DateTime(2026, 12, 21, 0, 10, 0)));
        Assert.False(ChartAxis.NeedsDate(new DateTime(2026, 12, 21, 13, 24, 40), new DateTime(2026, 12, 21, 13, 25, 10)));

        Assert.Equal("21.12 13:08", ChartAxis.FormatTime(new DateTime(2026, 12, 21, 13, 8, 15), withDate: true));
        Assert.Equal("13:24:40", ChartAxis.FormatTime(T0, withDate: false));
    }

    [Fact]
    public void Ticks_Stay_Ascending_For_Twenty_Four_Plus_Hour_History()
    {
        var first = new DateTime(2026, 12, 19, 11, 28, 53);
        var last = new DateTime(2026, 12, 21, 15, 18, 25);
        var ticks = ChartAxis.TimeTicks(first, last, 4);

        for (int i = 1; i < ticks.Count; i++)
            Assert.True(ticks[i] > ticks[i - 1]);
        Assert.Equal(first, ticks[0]);
        Assert.Equal(last, ticks[^1]);
    }

    private static void AssertNiceStep(double step)
    {
        double mag = Math.Pow(10, Math.Floor(Math.Log10(step)));
        double mantissa = Math.Round(step / mag, 6);
        Assert.Contains(mantissa, new[] { 1.0, 2.0, 5.0 });
    }
}
