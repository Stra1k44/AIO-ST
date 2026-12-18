using System;
using AIO.St.Stress;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class BenchmarkExtraTests
{
    private static readonly BenchmarkRunner Runner = new();

    [Fact]
    public void RunZlib_DoesNotThrow_And_ReturnsPositiveScore()
    {
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = Runner.RunZlib());

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal("ZLib", result!.Name);
        Assert.Equal("MB/s", result.Unit);
        Assert.True(result.Score > 0, "ZLib score should be > 0, details: " + result.Details);
    }

    [Fact]
    public void RunJulia_DoesNotThrow_And_ReturnsPositiveScore()
    {
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = Runner.RunJulia());

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal("Julia", result!.Name);
        Assert.Equal("Mops", result.Unit);
        Assert.True(result.Score > 0, "Julia score should be > 0, details: " + result.Details);
    }

    [Fact]
    public void RunFractal_DoesNotThrow_And_ReturnsPositiveScore()
    {
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = Runner.RunFractal());

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal("Fractal", result!.Name);
        Assert.Equal("Mops", result.Unit);
        Assert.True(result.Score > 0, "Fractal score should be > 0, details: " + result.Details);
    }

    [Fact]
    public void RunSinJulia_DoesNotThrow_And_ReturnsPositiveScore()
    {
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = Runner.RunSinJulia());

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal("SinJulia", result!.Name);
        Assert.Equal("Mops", result.Unit);
        Assert.True(result.Score > 0, "SinJulia score should be > 0, details: " + result.Details);
    }

    [Fact]
    public void RunGpgpu_DoesNotThrow_And_ReturnsNonNegativeScore()
    {
        BenchmarkResult? result = null;
        var ex = Record.Exception(() => result = new AIO.St.Stress.Benchmarks.GpgpuBenchmark().Run(TimeSpan.FromSeconds(1)));

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal("GPGPU", result!.Name);
        Assert.Equal("iter/s", result.Unit);
        Assert.True(result.Score >= 0, "GPGPU score should be >= 0, details: " + result.Details);
        Assert.DoesNotContain("Error:", result.Details ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ошибка", result.Details ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        if (result.Score == 0)
        {
            Assert.StartsWith("compute unavailable", result.Details ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
    }
}
