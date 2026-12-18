using AIO.St.App.Views;
using Xunit;

namespace AIO.St.Tests;

public class OsdGraphTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Local);
    private const double Left = 26, Top = 4, Width = 212, Height = 54;

    [Fact]
    public void Empty_Model_Reports_No_Data()
    {
        var model = new OsdGraphModel();
        var r = model.Build(T0, Left, Top, Width, Height);
        Assert.False(r.HasData);
        Assert.Empty(r.CpuPoints);
        Assert.Empty(r.GpuPoints);
        Assert.Null(r.CpuLast);
        Assert.Null(r.GpuLast);
    }

    [Fact]
    public void Add_Keeps_Samples_Inside_Sixty_Second_Window_And_Caps_Count()
    {
        var model = new OsdGraphModel();
        model.Add(45, 10, 50, 20, T0);
        model.Add(46, 11, 51, 21, T0.AddSeconds(61));
        Assert.Single(model.Samples);

        model.Clear();
        for (int i = 0; i < 45; i++)
            model.Add(40 + i % 5, 10, 50 + i % 5, 20, T0.AddSeconds(i * 1.5));
        Assert.Equal(OsdGraphModel.MaxSamples, model.Samples.Count);
        var last = model.Samples[^1].Time;
        Assert.All(model.Samples, s => Assert.True(last - s.Time <= OsdGraphModel.Window));
    }

    [Fact]
    public void Build_Plots_Temperature_Series_AutoScales_Y_And_Pins_Newest_To_Right()
    {
        var model = new OsdGraphModel();
        model.Add(50, 10, 70, 20, T0.AddSeconds(-30));
        model.Add(60, 20, 80, 30, T0);

        var r = model.Build(T0, Left, Top, Width, Height);

        Assert.True(r.HasData);
        Assert.False(r.UsingLoad);
        Assert.True(r.HasCpu);
        Assert.True(r.HasGpu);
        Assert.Equal(2, r.CpuPoints.Count);
        Assert.Equal(2, r.GpuPoints.Count);
        Assert.True(r.Min <= 50 && r.Min >= 40);
        Assert.True(r.Max >= 80 && r.Max <= 90);
        Assert.EndsWith("°", r.MinLabel);
        Assert.EndsWith("°", r.MaxLabel);

        // Oldest sample at 30 s age → halfway across; newest at the right edge.
        Assert.Equal(Left + Width * 0.5, r.CpuPoints[0].X, 3);
        Assert.Equal(Left + Width, r.CpuPoints[1].X, 3);
        Assert.Equal(r.CpuPoints[1].X, r.GpuPoints[1].X, 3);

        // GPU is hotter → higher on screen (smaller Y); all points inside the plot rect.
        Assert.True(r.GpuPoints[1].Y < r.CpuPoints[1].Y);
        foreach (var p in r.CpuPoints.Concat(r.GpuPoints))
        {
            Assert.InRange(p.X, Left, Left + Width);
            Assert.InRange(p.Y, Top, Top + Height);
        }

        Assert.NotNull(r.CpuLast);
        Assert.Equal(r.CpuPoints[1], r.CpuLast!.Value);
        Assert.Equal(r.GpuPoints[1], r.GpuLast!.Value);
    }

    [Fact]
    public void Build_Flat_Series_Uses_Minimum_Ten_Unit_Range()
    {
        var model = new OsdGraphModel();
        model.Add(50, 10, 50, 10, T0);
        var r = model.Build(T0, Left, Top, Width, Height);
        Assert.True(r.HasData);
        Assert.Equal(10, r.Max - r.Min, 3);
        Assert.True(r.Min <= 50 && r.Max >= 50);
    }

    [Fact]
    public void Build_Falls_Back_To_Loads_When_No_Temperatures()
    {
        var model = new OsdGraphModel();
        model.Add(null, 25, null, 75, T0.AddSeconds(-10));
        model.Add(null, 40, null, 60, T0);

        var r = model.Build(T0, Left, Top, Width, Height);

        Assert.True(r.HasData);
        Assert.True(r.UsingLoad);
        Assert.EndsWith("%", r.MinLabel);
        Assert.EndsWith("%", r.MaxLabel);
        Assert.Equal(2, r.CpuPoints.Count);
        Assert.Equal(2, r.GpuPoints.Count);
        Assert.True(r.GpuPoints[0].Y < r.CpuPoints[0].Y); // 75% above 25%
        Assert.InRange(r.Min, 0, 25);
        Assert.InRange(r.Max, 75, 100);
    }

    [Fact]
    public void Build_Supports_Single_Gpu_Only_And_Skips_Nulls()
    {
        var model = new OsdGraphModel();
        model.Add(null, null, 55, null, T0.AddSeconds(-20));
        model.Add(null, null, null, null, T0.AddSeconds(-10));
        model.Add(null, null, 65, null, T0);

        var r = model.Build(T0, Left, Top, Width, Height);

        Assert.True(r.HasData);
        Assert.False(r.HasCpu);
        Assert.True(r.HasGpu);
        Assert.Empty(r.CpuPoints);
        Assert.Equal(2, r.GpuPoints.Count);
        Assert.Equal(Left + Width, r.GpuPoints[1].X, 3);
        Assert.Equal(Left + Width * (1 - 20.0 / 60.0), r.GpuPoints[0].X, 3);
    }

    [Fact]
    public void Add_Ignores_Invalid_Values()
    {
        var model = new OsdGraphModel();
        model.Add(double.NaN, double.PositiveInfinity, -5, 150, T0);
        Assert.All(model.Samples, s =>
        {
            Assert.Null(s.CpuTemp);
            Assert.Null(s.CpuLoad);
            Assert.Null(s.GpuTemp);
            Assert.Null(s.GpuLoad);
        });
        var r = model.Build(T0, Left, Top, Width, Height);
        Assert.False(r.HasData);
    }

    [Fact]
    public void Build_Returns_No_Data_For_NonPositive_Plot_Size()
    {
        var model = new OsdGraphModel();
        model.Add(50, 10, 60, 20, T0);
        Assert.False(model.Build(T0, Left, Top, 0, Height).HasData);
        Assert.False(model.Build(T0, Left, Top, Width, 0).HasData);
    }
}
