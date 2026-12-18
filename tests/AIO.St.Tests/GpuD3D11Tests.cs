using AIO.St.Stress;
using AIO.St.Stress.Engines;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class GpuD3D11Tests
{
    [Fact]
    public void GpuD3D11ComputeStressEngine_Run_Two_Seconds_Does_Not_Throw()
    {
        var engine = new GpuD3D11ComputeStressEngine();
        Assert.Equal(StressKind.GpuD3D11, engine.Kind);

        var config = new StressConfig
        {
            Kind = StressKind.GpuD3D11,
            Duration = TimeSpan.FromSeconds(2),
            MaxTemperatureC = 0,
        };

        StressResult? result = null;
        var ex = Record.Exception(() => result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None));

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal(StressKind.GpuD3D11, result!.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Samples.Count >= 1 || !string.IsNullOrWhiteSpace(result.Summary),
            "GPU D3D11: либо есть сэмплы, либо graceful Summary");
        if (result.Samples.Count > 0)
        {
            Assert.Equal("iter/s", result.ThroughputUnit);
            Assert.True(result.ThroughputAvg > 0, "ThroughputAvg (iter/s) должен быть > 0 при наличии сэмплов");
        }
    }

    [Fact]
    public void GpuD3D11ComputeStressEngine_Cancelled_Token_Stops_Quickly()
    {
        var engine = new GpuD3D11ComputeStressEngine();
        var config = new StressConfig
        {
            Kind = StressKind.GpuD3D11,
            Duration = TimeSpan.FromSeconds(30),
            MaxTemperatureC = 0,
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        StressResult? result = null;
        var ex = Record.Exception(() => result = engine.Run(config, new Progress<StressSample>(), cts.Token));

        Assert.Null(ex);
        Assert.NotNull(result);
        Assert.Equal(StressKind.GpuD3D11, result!.Kind);
        Assert.Equal(0, result.Errors);
        Assert.True(result.Duration < TimeSpan.FromSeconds(10), "Отмена по ct должна останавливать движок досрочно");
    }

    [Fact]
    public void StressTestRunner_SupportedKinds_Contains_GpuD3D11()
    {
        var kinds = StressTestRunner.SupportedKinds;

        Assert.NotNull(kinds);
        Assert.Contains(StressKind.GpuD3D11, kinds);
        Assert.Contains(StressKind.GpuCompute, kinds);
    }

    [Fact]
    public void StressKindParser_Parses_GpuD3D11()
    {
        Assert.True(StressKindParser.TryParse("gpud3d11", out var kind));
        Assert.Equal(StressKind.GpuD3D11, kind);

        Assert.True(StressKindParser.TryParse(" GPUd3d11 ", out var kindTrimmed));
        Assert.Equal(StressKind.GpuD3D11, kindTrimmed);

        Assert.False(StressKindParser.TryParse("gpud3d12", out _));
    }

    [Fact]
    public void GpuD3D11ComputeStressEngine_ForcedFallback_Uses_OpenGL_And_Notes_It()
    {
        const string variable = "AIO_ST_D3D11_FORCE_FALLBACK";
        string? previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, "1");

            var engine = new GpuD3D11ComputeStressEngine();
            var config = new StressConfig
            {
                Kind = StressKind.GpuD3D11,
                Duration = TimeSpan.FromSeconds(1),
                MaxTemperatureC = 0,
            };

            var result = engine.Run(config, new Progress<StressSample>(), CancellationToken.None);

            Assert.NotNull(result);
            Assert.Equal(StressKind.GpuD3D11, result.Kind);
            Assert.Equal(0, result.Errors);
            Assert.Contains(GpuD3D11ComputeStressEngine.FallbackNote, result.Summary);
            Assert.Contains("OpenGL", result.Summary);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }

    [Fact]
    public void GpuD3D11_FallbackNote_Mentions_OpenGL()
    {
        Assert.Contains("D3D11 недоступен", GpuD3D11ComputeStressEngine.FallbackNote);
        Assert.Contains("OpenGL", GpuD3D11ComputeStressEngine.FallbackNote);
    }
}
