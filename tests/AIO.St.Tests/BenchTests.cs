using System;
using System.Collections.Generic;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class BenchTests
{
    private static readonly BenchmarkRunner Runner = new();

    [Fact]
    public void RunAes_DoesNotThrow_And_ReturnsPositiveScore()
    {
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = Runner.RunAes());

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(result!.Name));
        Assert.Equal("AES", result.Name);
        Assert.Equal("MB/s", result.Unit);
        Assert.True(result.Score > 0, "AES score should be > 0, details: " + result.Details);
    }

    [Fact]
    public void RunSha_DoesNotThrow_And_ReturnsPositiveScore()
    {
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = Runner.RunSha());

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(result!.Name));
        Assert.Equal("SHA-256", result.Name);
        Assert.Equal("MB/s", result.Unit);
        Assert.True(result.Score > 0, "SHA-256 score should be > 0, details: " + result.Details);
    }

    [Fact]
    public void RunMemoryLatency_DoesNotThrow_And_ReturnsPositiveScore()
    {
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = Runner.RunMemoryLatency());

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(result!.Name));
        Assert.Equal("Memory Latency", result.Name);
        Assert.Equal("ns", result.Unit);
        Assert.True(result.Score > 0, "Memory Latency score should be > 0, details: " + result.Details);
    }

    [Fact]
    public void RunDiskRandom_DoesNotThrow_And_ReturnsPositiveScore()
    {
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = Runner.RunDiskRandom());

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(result!.Name));
        Assert.Equal("Disk 4K Random", result.Name);
        Assert.Equal("IOPS", result.Unit);
        Assert.True(result.Score > 0, "Disk 4K Random score should be > 0, details: " + result.Details);
    }

    [Fact]
    public void RunAll_ContainsNewBenchmarks()
    {
        List<BenchmarkResult>? results = null;
        var ex = Record.Exception(() => results = Runner.RunAll());

        Assert.Null(ex);
        Assert.NotNull(results);
        foreach (var expected in new[] { "AES", "SHA-256", "Memory Latency", "Disk 4K Random" })
        {
            Assert.Contains(results!, r => r.Name == expected);
        }
    }

    [Theory]
    [InlineData(999)]
    [InlineData(-1)]
    public void AtaSmart_TryRead_InvalidDisk_ReturnsNull_And_DoesNotThrow(int diskNumber)
    {
        AtaHealth? health = null;
        var ex = Record.Exception(() => health = AtaSmart.TryRead(diskNumber));

        Assert.Null(ex);
        Assert.Null(health);
    }

    [Fact]
    public void AtaSmart_TryRead_Disk0_DoesNotThrow_And_Returns_Sane_Values_Or_Null()
    {
        AtaHealth? health = null;
        var ex = Record.Exception(() => health = AtaSmart.TryRead(0));

        Assert.Null(ex);

        // Без прав администратора или на NVMe диске возвращается null — это допустимо.
        if (health != null)
        {
            Assert.InRange(health.TemperatureC, 0, 150);
            Assert.InRange(health.Wear, 0, 100);
            Assert.True(health.PowerOnHours >= 0);
            Assert.True(health.ReadErrors >= 0);
            Assert.True(health.WriteErrors >= 0);
            Assert.False(string.IsNullOrWhiteSpace(health.Health));
        }
    }

    [Fact]
    public void AtaSmart_ParseSmartData_HealthyDrive_ParsesAttributes()
    {
        var data = new byte[512];
        // attribute 5: Reallocated_Sector_Ct = 0
        PutAttr(data, 0, id: 5, value: 100, raw: 0);
        // attribute 9: Power_On_Hours = 1234
        PutAttr(data, 1, id: 9, value: 98, raw: 1234);
        // attribute 187: Reported_Uncorrect = 2
        PutAttr(data, 2, id: 187, value: 100, raw: 2);
        // attribute 194: Temperature_Celsius raw low byte = 35
        PutAttr(data, 3, id: 194, value: 65, raw: 35);
        // attribute 197: Current_Pending_Sector = 0
        PutAttr(data, 4, id: 197, value: 100, raw: 0);
        // attribute 198: Offline_Uncorrectable = 0
        PutAttr(data, 5, id: 198, value: 100, raw: 0);
        // attribute 233: Media_Wearout_Indicator normalized = 90 -> wear 10
        PutAttr(data, 6, id: 233, value: 90, raw: 0x1234);
        // attribute 241: Total_LBAs_Written = 5000000
        PutAttr(data, 7, id: 241, value: 99, raw: 5_000_000);

        var health = AtaSmart.ParseSmartData(data);

        Assert.NotNull(health);
        Assert.Equal(35, health!.TemperatureC);
        Assert.Equal(1234, health.PowerOnHours);
        Assert.Equal(10, health.Wear);
        Assert.Equal(2, health.ReadErrors);
        Assert.Equal(0, health.WriteErrors);
        Assert.Equal("OK", health.Health);
        Assert.Equal(5_000_000, health.TotalLbasWritten);
    }

    [Fact]
    public void AtaSmart_ParseSmartData_BadSectors_ReturnsWarning()
    {
        var data = new byte[512];
        PutAttr(data, 0, id: 5, value: 100, raw: 8);
        PutAttr(data, 1, id: 9, value: 98, raw: 100);
        PutAttr(data, 2, id: 194, value: 65, raw: 40);
        PutAttr(data, 3, id: 197, value: 100, raw: 3);
        PutAttr(data, 4, id: 198, value: 100, raw: 1);

        var health = AtaSmart.ParseSmartData(data);

        Assert.NotNull(health);
        Assert.Equal(40, health!.TemperatureC);
        Assert.Equal(3, health.WriteErrors);
        Assert.Equal("WARNING", health.Health);
    }

    [Fact]
    public void AtaSmart_ParseSmartData_Empty_ReturnsNull()
    {
        Assert.Null(AtaSmart.ParseSmartData(new byte[512]));
    }

    private static void PutAttr(byte[] data, int slot, byte id, byte value, long raw)
    {
        int off = 2 + slot * 12;
        data[off] = id;
        data[off + 3] = value;
        data[off + 4] = value;
        for (int i = 0; i < 6; i++)
        {
            data[off + 5 + i] = (byte)(raw >> (8 * i));
        }
    }
}
