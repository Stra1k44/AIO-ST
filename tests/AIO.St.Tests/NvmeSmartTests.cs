using System;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class NvmeSmartTests
{
    [Theory]
    [InlineData(999)]
    [InlineData(-1)]
    public void TryRead_InvalidDisk_ReturnsNull_And_DoesNotThrow(int diskNumber)
    {
        NvmeHealth? health = null;
        var ex = Record.Exception(() => health = NvmeSmart.TryRead(diskNumber));

        Assert.Null(ex);
        Assert.Null(health);
    }

    [Fact]
    public void TryRead_Disk0_DoesNotThrow_And_Returns_Sane_Values_Or_Null()
    {
        NvmeHealth? health = null;
        var ex = Record.Exception(() => health = NvmeSmart.TryRead(0));

        Assert.Null(ex);

        // Без прав администратора или на не-NVMe диске возвращается null — это допустимо.
        if (health != null)
        {
            Assert.InRange(health.TemperatureC, 0, 100);
            Assert.InRange(health.Wear, 0, 100);
            Assert.True(health.PowerOnHours >= 0);
            Assert.True(health.MediaErrors >= 0);
            Assert.True(health.ErrorLogEntries >= 0);
            Assert.InRange(health.CriticalWarning, 0, 255);
        }
    }
}
