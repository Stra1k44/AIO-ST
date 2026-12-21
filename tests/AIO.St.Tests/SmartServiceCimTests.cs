using System;
using System.Collections.Generic;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class SmartServiceCimTests
{
    private static Dictionary<string, object?> Disk() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["FriendlyName"] = "Test SATA SSD",
        ["MediaType"] = (ushort)4,
        ["BusType"] = (ushort)11,
        ["Size"] = (ulong)500107862016,
        ["HealthStatus"] = (ushort)0
    };

    [Fact]
    public void Build_WithCimCounterValues_MapsAllFields()
    {
        var counter = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Temperature"] = (ushort)34,
            ["Wear"] = (ulong)12,
            ["PowerOnHours"] = (ulong)1234,
            ["ReadErrorsTotal"] = (ulong)2,
            ["WriteErrorsTotal"] = (ulong)3
        };

        var info = SmartService.Build(Disk(), counter, "0");

        Assert.Equal("Test SATA SSD", info.Model);
        Assert.Equal("SSD", info.MediaType);
        Assert.Equal(466, info.SizeGb);
        Assert.Equal("OK", info.Health);
        Assert.Equal(34, info.TemperatureC);
        Assert.Equal(12, info.Wear);
        Assert.Equal(1234, info.PowerOnHours);
        Assert.Equal(2, info.ReadErrors);
        Assert.Equal(3, info.WriteErrors);
    }

    [Fact]
    public void Build_WithNullCounterValues_UsesSentinels()
    {
        var counter = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Temperature"] = null,
            ["Wear"] = null,
            ["PowerOnHours"] = null,
            ["ReadErrorsTotal"] = null,
            ["WriteErrorsTotal"] = null
        };

        var info = SmartService.Build(Disk(), counter, diskNumber: null);

        Assert.Equal(0, info.TemperatureC);
        Assert.Equal(0, info.Wear);
        Assert.Equal(-1, info.PowerOnHours);
        Assert.Equal(-1, info.ReadErrors);
        Assert.Equal(-1, info.WriteErrors);
    }

    [Fact]
    public void Build_WearAndTemperatureOutOfRange_ClampedOrZeroed()
    {
        var counter = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Temperature"] = (ushort)200,
            ["Wear"] = (ulong)150,
            ["PowerOnHours"] = (ulong)10,
            ["ReadErrorsTotal"] = (ulong)0,
            ["WriteErrorsTotal"] = (ulong)0
        };

        var info = SmartService.Build(Disk(), counter, "0");

        Assert.Equal(0, info.TemperatureC);
        Assert.Equal(100, info.Wear);
        Assert.Equal(0, info.ReadErrors);
        Assert.Equal(0, info.WriteErrors);

        var negative = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Temperature"] = (ushort)34,
            ["Wear"] = (long)-5,
            ["PowerOnHours"] = (long)-5
        };

        var info2 = SmartService.Build(Disk(), negative, "0");
        Assert.Equal(0, info2.Wear);
        Assert.Equal(-1, info2.PowerOnHours);
        Assert.Equal(-1, info2.ReadErrors);
        Assert.Equal(-1, info2.WriteErrors);
        Assert.Equal(34, info2.TemperatureC);
    }

    [Fact]
    public void Collect_DoesNotThrow_AndReturnsNonNull()
    {
        List<SmartInfo>? list = null;
        var ex = Record.Exception(() => list = new SmartService().Collect());
        Assert.Null(ex);
        Assert.NotNull(list);
    }
}
