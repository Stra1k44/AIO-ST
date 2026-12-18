using System;
using System.Collections.Generic;
using AIO.St.App.Services;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;
using Xunit;

namespace AIO.St.Tests;

public class StressAlertTests
{
    private static StressSample S(double seconds, double clock, double temp, double load) => new()
    {
        Seconds = seconds,
        CpuClockMhz = clock,
        CpuTempC = temp,
        CpuLoadPct = load
    };

    [Fact]
    public void NoData_ProducesNoEventsAndNoToast()
    {
        var svc = new StressAlertService();

        var r1 = svc.Observe(null);
        var r2 = svc.Observe(new StressSample());
        var r3 = svc.Observe(S(0.2, double.NaN, 255, 100));

        Assert.False(r1.HasNewEvents);
        Assert.False(r2.HasNewEvents);
        Assert.False(r3.HasNewEvents);
        Assert.False(r1.ToastDue);
        Assert.False(r2.ToastDue);
        Assert.False(r3.ToastDue);
        Assert.Equal(0, svc.EventCount);
        Assert.False(svc.Detected);
    }

    [Fact]
    public void TemperatureEvent_ReportedOnce_FirstSampleToasts()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = new StressAlertService(utcNow: () => now);

        var r1 = svc.Observe(S(0.0, 4900, 96, 60));
        Assert.True(r1.HasNewEvents);
        Assert.Single(r1.NewEvents);
        Assert.Equal(ThrottlingKind.Temperature, r1.NewEvents[0].Kind);
        Assert.Equal(96, r1.NewEvents[0].TempC, 3);
        Assert.True(r1.ToastDue);
        Assert.Equal(1, r1.TotalEvents);

        var r2 = svc.Observe(S(0.2, 4900, 97, 60));
        Assert.False(r2.HasNewEvents);
        Assert.False(r2.ToastDue);
        Assert.Equal(1, svc.EventCount);
    }

    [Fact]
    public void FrequencyAndGeneral_ReportedOnDrop_SingleEventPerEpisode()
    {
        var svc = new StressAlertService();

        // First dropped sample: General (clock drop > 15 %), not yet Frequency (> 2 samples).
        svc.Observe(S(0.0, 4900, 78, 100));
        var drop1 = svc.Observe(S(0.2, 3920, 78, 100));
        Assert.Single(drop1.NewEvents);
        Assert.Equal(ThrottlingKind.General, drop1.NewEvents[0].Kind);
        Assert.True(drop1.ToastDue);

        var drop2 = svc.Observe(S(0.4, 3920, 78, 100));
        Assert.False(drop2.HasNewEvents);

        var drop3 = svc.Observe(S(0.6, 3920, 78, 100));
        Assert.Single(drop3.NewEvents);
        Assert.Equal(ThrottlingKind.Frequency, drop3.NewEvents[0].Kind);
        Assert.Equal(4900, drop3.PeakClockMhz, 3);
        Assert.Equal(3920, drop3.NewEvents[0].ClockMhz, 3);
        Assert.Equal(78, drop3.NewEvents[0].TempC, 3);

        // Still the same episode — no repeats.
        var drop4 = svc.Observe(S(0.8, 3920, 78, 100));
        Assert.False(drop4.HasNewEvents);
        Assert.Equal(2, svc.EventCount);
    }

    [Fact]
    public void ToastCooldown_SuppressesToastsWithin15s_ButStillReportsNewEvents()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = new StressAlertService(utcNow: () => now);

        // 1) t=0 → toast.
        var first = svc.Observe(S(0.0, 4900, 96, 60));
        Assert.True(first.ToastDue);
        Assert.Single(first.NewEvents);

        // 2) t=5s: cool down, re-arm the temperature episode, fire again → new event, NO toast.
        now = now.AddSeconds(5);
        svc.Observe(S(0.2, 4900, 80, 60));
        var second = svc.Observe(S(0.4, 4900, 96, 60));
        Assert.Single(second.NewEvents);
        Assert.False(second.ToastDue);
        Assert.Equal(2, second.TotalEvents);

        // 3) t=14.9s: still inside the 15 s window → NO toast.
        now = now.AddSeconds(9.9);
        svc.Observe(S(0.6, 4900, 80, 60));
        var third = svc.Observe(S(0.8, 4900, 96, 60));
        Assert.Single(third.NewEvents);
        Assert.False(third.ToastDue);
        Assert.Equal(3, third.TotalEvents);

        // 4) t=15.0s from the first toast: cooldown elapsed → toast again.
        now = now.AddSeconds(0.1);
        svc.Observe(S(1.0, 4900, 80, 60));
        var fourth = svc.Observe(S(1.2, 4900, 96, 60));
        Assert.Single(fourth.NewEvents);
        Assert.True(fourth.ToastDue);
        Assert.Equal(4, fourth.TotalEvents);
    }

    [Fact]
    public void MultipleKindsOnSameSample_SingleToast()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = new StressAlertService(utcNow: () => now);

        // Warm-up at peak; then a single drop sample at >=95 °C fires General (and not yet Frequency).
        svc.Observe(S(0.0, 4900, 78, 100));
        var r = svc.Observe(S(0.2, 3920, 96, 100));
        Assert.Equal(2, r.NewEvents.Count); // General + Temperature on the same sample
        Assert.Contains(r.NewEvents, e => e.Kind == ThrottlingKind.General);
        Assert.Contains(r.NewEvents, e => e.Kind == ThrottlingKind.Temperature);
        Assert.True(r.ToastDue); // one toast flag for all fresh events
        Assert.Equal(2, r.TotalEvents);

        // Next samples inside cooldown: frequency event appears on the 3rd drop, but no toast.
        var r2 = svc.Observe(S(0.4, 3920, 96, 100));
        Assert.False(r2.HasNewEvents);

        var r3 = svc.Observe(S(0.6, 3920, 96, 100));
        Assert.Single(r3.NewEvents);
        Assert.Equal(ThrottlingKind.Frequency, r3.NewEvents[0].Kind);
        Assert.False(r3.ToastDue);
    }

    [Fact]
    public void Reset_ClearsDetectorCountAndToastCooldown()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = new StressAlertService(utcNow: () => now);

        var first = svc.Observe(S(0.0, 4900, 96, 60));
        Assert.True(first.ToastDue);
        Assert.Equal(1, svc.EventCount);

        svc.Reset();
        Assert.False(svc.Detected);
        Assert.Equal(0, svc.EventCount);

        // After a reset the very next event must toast immediately (cooldown cleared), even at the same clock time.
        var afterReset = svc.Observe(S(0.0, 4900, 96, 60));
        Assert.Single(afterReset.NewEvents);
        Assert.True(afterReset.ToastDue);
        Assert.Equal(1, afterReset.TotalEvents);
    }

    [Fact]
    public void CustomCooldown_IsHonored()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = new StressAlertService(utcNow: () => now, toastCooldown: TimeSpan.FromSeconds(2));

        Assert.True(svc.Observe(S(0.0, 4900, 96, 60)).ToastDue);
        now = now.AddSeconds(1);
        svc.Observe(S(0.2, 4900, 80, 60));
        Assert.False(svc.Observe(S(0.4, 4900, 96, 60)).ToastDue);
        now = now.AddSeconds(1);
        svc.Observe(S(0.6, 4900, 80, 60));
        Assert.True(svc.Observe(S(0.8, 4900, 96, 60)).ToastDue);
    }
}
