using System;
using System.Collections.Generic;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;
using Xunit;

namespace AIO.St.Tests;

public class ThrottlingTests
{
    private static StressSample S(double seconds, double clock, double temp, double load) => new()
    {
        Seconds = seconds,
        CpuClockMhz = clock,
        CpuTempC = temp,
        CpuLoadPct = load,
        GpuLoadPct = 0,
        GpuTempC = 0,
        RamUsedPct = 50
    };

    private static List<StressSample> Steady(int n = 10, double clock = 4900, double temp = 75, double load = 100)
    {
        var list = new List<StressSample>(n);
        for (int i = 0; i < n; i++) list.Add(S(i * 0.2, clock, temp, load));
        return list;
    }

    [Fact]
    public void Detector_SteadyClock_NoThrottling()
    {
        var d = new ThrottlingDetector();
        d.ObserveRange(Steady());

        Assert.False(d.Detected);
        Assert.Equal(0, d.Count);
        Assert.Empty(d.Events);
        Assert.Equal(4900, d.PeakClockMhz, 3);
        Assert.Equal(4900, d.MinClockMhz, 3);
        Assert.Equal(75, d.MaxTempC, 3);
        Assert.Equal(-1, d.FirstEventSeconds, 3);
        Assert.Equal(-1, d.LastEventSeconds, 3);
    }

    [Fact]
    public void Detector_Drop20Percent_AtFullLoad_Detected()
    {
        var d = new ThrottlingDetector();
        d.Observe(S(0.0, 4900, 78, 100));
        // Падение >15% (4900 * 0.85 = 4165): 3920 — это -20%.
        for (int i = 1; i <= 5; i++) d.Observe(S(i * 0.2, 3920, 78, 100));

        Assert.True(d.Detected);
        Assert.True(d.Count >= 1);
        Assert.Contains(d.Events, e => e.Kind == ThrottlingKind.Frequency);
        Assert.Contains(d.Events, e => e.Kind == ThrottlingKind.General);
        Assert.Equal(4900, d.PeakClockMhz, 3);
        Assert.Equal(3920, d.MinClockMhz, 3);
        Assert.Equal(78, d.MaxTempC, 3);
        Assert.True(d.FirstEventSeconds >= 0.2 - 1e-9);
        Assert.True(d.LastEventSeconds >= d.FirstEventSeconds);

        var first = d.Events[0];
        Assert.Equal(0.2, first.TimestampSeconds, 3);
        Assert.Equal(3920, first.ClockMhz, 3);
        Assert.Equal(78, first.TempC, 3);
        Assert.Equal(100, first.LoadPct, 3);

        string summary = d.BuildSummary();
        Assert.StartsWith("троттлинг:", summary);
        Assert.Contains("частота 4900→3920 МГц", summary);
        Assert.Contains("78 °C", summary);
    }

    [Fact]
    public void Detector_Temperature96_Detected_EvenWithSteadyClock()
    {
        var d = new ThrottlingDetector();
        for (int i = 0; i < 6; i++) d.Observe(S(i * 0.2, 4900, 96, 60));

        Assert.True(d.Detected);
        Assert.Equal(1, d.Count);
        Assert.Equal(ThrottlingKind.Temperature, d.Events[0].Kind);
        Assert.Equal(96, d.Events[0].TempC, 3);
        Assert.Equal(96, d.MaxTempC, 3);
        Assert.Equal("троттлинг: 1 событие, 96 °C", d.BuildSummary());
        Assert.Contains("throttling:", "CPU: 100% load, throttling: 1 event(s)");
    }

    [Fact]
    public void Detector_TemperatureEdgeTriggered_OneEventPerEpisode()
    {
        var d = new ThrottlingDetector();
        // 3 сэмпла >= 95, затем ниже, затем снова >= 95 → ровно 2 события.
        for (int i = 0; i < 3; i++) d.Observe(S(i * 0.2, 4900, 96, 60));
        for (int i = 3; i < 6; i++) d.Observe(S(i * 0.2, 4900, 80, 60));
        for (int i = 6; i < 9; i++) d.Observe(S(i * 0.2, 4900, 97, 60));

        Assert.Equal(2, d.Count);
        Assert.Equal(0.0, d.FirstEventSeconds, 3);
        Assert.Equal(1.2, d.LastEventSeconds, 3);
        Assert.Equal("троттлинг: 2 события, 97 °C", d.BuildSummary());
    }

    [Fact]
    public void Detector_NoClockOrTempData_DoesNotThrow_AndNoEvents()
    {
        var d = new ThrottlingDetector();
        var ex = Record.Exception(() =>
        {
            d.Observe(null!);
            d.Observe(new StressSample());
            d.Observe(S(0.2, 0, 0, 100));
            d.Observe(S(0.4, double.NaN, double.NaN, 100));
            d.Observe(S(0.6, double.PositiveInfinity, 255, 100));
            d.ObserveRange(null!);
        });

        Assert.Null(ex);
        Assert.False(d.Detected);
        Assert.Equal(0, d.Count);
        Assert.Equal(0, d.PeakClockMhz, 3);
        Assert.Equal(0, d.MinClockMhz, 3);
        Assert.Equal(0, d.MaxTempC, 3);
        Assert.False(d.HasClockData);
        Assert.False(d.HasTemperatureData);
    }

    [Fact]
    public void Detector_FrequencyRequiresMoreThanTwoSamples()
    {
        var d = new ThrottlingDetector();
        d.Observe(S(0.0, 5000, 78, 100));
        // Ровно 2 сэмпла падения: общий триггер есть, частотный (нужно >2 сэмплов) ещё нет.
        d.Observe(S(0.2, 4000, 78, 100));
        d.Observe(S(0.4, 4000, 78, 100));

        Assert.DoesNotContain(d.Events, e => e.Kind == ThrottlingKind.Frequency);
        Assert.Contains(d.Events, e => e.Kind == ThrottlingKind.General);

        d.Observe(S(0.6, 4000, 78, 100));
        Assert.Contains(d.Events, e => e.Kind == ThrottlingKind.Frequency);
    }

    [Fact]
    public void Detector_Reset_ClearsState()
    {
        var d = new ThrottlingDetector();
        d.ObserveRange(Steady(clock: 4900, temp: 96, load: 100));
        Assert.True(d.Detected);

        d.Reset();

        Assert.False(d.Detected);
        Assert.Equal(0, d.Count);
        Assert.Equal(0, d.PeakClockMhz, 3);
        Assert.Equal(-1, d.FirstEventSeconds, 3);
    }

    [Fact]
    public void ResultBuilder_FillsThrottlingFields_AndSummary()
    {
        var samples = new List<StressSample> { S(0.0, 4900, 78, 100) };
        for (int i = 1; i <= 5; i++) samples.Add(S(i * 0.2, 3920, 78, 100));

        var result = ResultBuilder.Build(StressKind.Cpu, TimeSpan.FromSeconds(1.2), 0, samples,
            stoppedByTemp: false, throughputAvg: 0, throughputUnit: "");

        Assert.True(result.ThrottlingDetected);
        Assert.True(result.ThrottlingEvents >= 1);
        Assert.StartsWith("троттлинг:", result.ThrottlingSummary);
        Assert.Contains("частота", result.ThrottlingSummary);
        Assert.Contains($"throttling: {result.ThrottlingEvents} event(s)", result.Summary);
        Assert.StartsWith("CPU:", result.Summary);
    }

    [Fact]
    public void ResultBuilder_NoThrottling_LeavesSummaryUntouched()
    {
        var samples = Steady();
        var result = ResultBuilder.Build(StressKind.Cpu, TimeSpan.FromSeconds(2), 0, samples,
            stoppedByTemp: false, throughputAvg: 0, throughputUnit: "");

        Assert.False(result.ThrottlingDetected);
        Assert.Equal(0, result.ThrottlingEvents);
        Assert.Equal("", result.ThrottlingSummary);
        Assert.DoesNotContain("throttling", result.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResultBuilder_NoSensorData_DoesNotThrow_AndNoThrottling()
    {
        var samples = new List<StressSample>
        {
            new() { Seconds = 0.2, CpuClockMhz = 0, CpuTempC = 0, CpuLoadPct = 100 },
            new() { Seconds = 0.4, CpuClockMhz = 0, CpuTempC = 0, CpuLoadPct = 100 }
        };

        var result = ResultBuilder.Build(StressKind.Cpu, TimeSpan.FromSeconds(0.4), 0, samples,
            stoppedByTemp: false, throughputAvg: 0, throughputUnit: "");

        Assert.False(result.ThrottlingDetected);
        Assert.Equal(0, result.ThrottlingEvents);
        Assert.Equal("", result.ThrottlingSummary);
    }

    [Fact]
    public void EventsPlural_RussianRules()
    {
        Assert.Equal("1 событие", ThrottlingDetector.EventsPlural(1));
        Assert.Equal("2 события", ThrottlingDetector.EventsPlural(2));
        Assert.Equal("4 события", ThrottlingDetector.EventsPlural(4));
        Assert.Equal("5 событий", ThrottlingDetector.EventsPlural(5));
        Assert.Equal("11 событий", ThrottlingDetector.EventsPlural(11));
        Assert.Equal("12 событий", ThrottlingDetector.EventsPlural(12));
        Assert.Equal("21 событие", ThrottlingDetector.EventsPlural(21));
        Assert.Equal("22 события", ThrottlingDetector.EventsPlural(22));
    }
}
