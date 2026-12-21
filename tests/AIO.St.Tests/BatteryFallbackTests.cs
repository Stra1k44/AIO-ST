using AIO.St.Core.Models;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class BatteryFallbackTests
{
    private const string BatteryReportHtml = """
<!DOCTYPE html>
<html><head><meta charset="utf-8"><style>td { font: 12px Segoe UI; }</style></head>
<body>
<h1>Battery report</h1>
<table>
<tr><td>NAME</td><td>AC14B18</td></tr>
<tr><td>MANUFACTURER</td><td>Acer</td></tr>
<tr>
  <td>DESIGN CAPACITY</td>
  <td>36,712 mWh</td>
</tr>
<tr>
  <td>FULL CHARGE CAPACITY</td>
  <td>24,147 mWh</td>
</tr>
<tr><td>CYCLE COUNT</td><td>128</td></tr>
</table>
</body></html>
""";

    [Fact]
    public void ParseBatteryReportHtml_ReadsDesignFullAndCycleCount()
    {
        var data = BatteryFallback.ParseBatteryReportHtml(BatteryReportHtml);

        Assert.Equal(36712, data.DesignCapacity);
        Assert.Equal(24147, data.FullChargeCapacity);
        Assert.Equal(128, data.CycleCount);
        Assert.True(data.HasAny);
    }

    [Fact]
    public void ParseBatteryReportHtml_SupportsRussianLabelsAndNbsp()
    {
        string html = "<html><body><table>" +
                      "<tr><td>ПРОЕКТНАЯ ЁМКОСТЬ</td><td>50&nbsp;000 мВт·ч</td></tr>" +
                      "<tr><td>ПОЛНАЯ ЁМКОСТЬ ЗАРЯДА</td><td>30 000 мВт·ч</td></tr>" +
                      "</table></body></html>";

        var data = BatteryFallback.ParseBatteryReportHtml(html);

        Assert.Equal(50000, data.DesignCapacity);
        Assert.Equal(30000, data.FullChargeCapacity);
        Assert.Equal(0, data.CycleCount);
    }

    [Fact]
    public void ParseBatteryReportHtml_NoBattery_ReturnsZeros()
    {
        var data = BatteryFallback.ParseBatteryReportHtml("<html><body><p>No battery found</p></body></html>");
        Assert.Equal(0, data.DesignCapacity);
        Assert.Equal(0, data.FullChargeCapacity);
        Assert.Equal(0, data.CycleCount);
        Assert.False(data.HasAny);

        Assert.False(BatteryFallback.ParseBatteryReportHtml(null).HasAny);
        Assert.False(BatteryFallback.ParseBatteryReportHtml("").HasAny);
    }

    [Fact]
    public void Apply_FillsMissingCapacities_RecomputesHealth_AndKeepsKnownValues()
    {
        var info = new BatteryInfo
        {
            Present = true,
            Name = "AC14B18",
            DesignCapacity = 0,
            FullChargeCapacity = 0,
        };

        BatteryFallback.Apply(info, new BatteryCapacityData(36712, 24147, 42));

        Assert.True(info.Present);
        Assert.Equal(36712, info.DesignCapacity);
        Assert.Equal(24147, info.FullChargeCapacity);
        Assert.Equal(42, info.CycleCount);
        Assert.Equal(65.8, info.HealthPct);
        Assert.Equal(34.2, info.WearPct);

        // Zero fallback values must not wipe already collected data.
        BatteryFallback.Apply(info, default);
        Assert.Equal(36712, info.DesignCapacity);
        Assert.Equal(24147, info.FullChargeCapacity);
        Assert.Equal(42, info.CycleCount);
        Assert.Equal(65.8, info.HealthPct);
    }

    [Fact]
    public void Merge_TakesFirstKnownValue()
    {
        var a = new BatteryCapacityData(0, 24147, 0);
        var b = new BatteryCapacityData(36712, 20000, 12);

        var merged = a.Merge(b);

        Assert.Equal(36712, merged.DesignCapacity);
        Assert.Equal(24147, merged.FullChargeCapacity);
        Assert.Equal(12, merged.CycleCount);
    }

    [Fact]
    public void Apply_NoData_LeavesDesktopBatteryAbsent()
    {
        var info = new BatteryInfo();

        BatteryFallback.Apply(info, default);

        Assert.False(info.Present);
        Assert.Equal(0, info.DesignCapacity);
        Assert.Equal(0, info.FullChargeCapacity);
        Assert.Equal(0, info.CycleCount);
        Assert.Null(info.HealthPct);
    }
}
