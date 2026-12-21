using System.Collections.Generic;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class ReportExtrasTests
{
    private static ReportData Data()
    {
        return new ReportData
        {
            Hardware = new HardwareInfo { HostName = "PC1", CpuName = "Test CPU" },
            VerdictDetails = new List<VerdictLine>
            {
                new() { Area = "SMART", Status = "Ok", Title = "OK", Detail = "все накопители в норме" },
                new() { Area = "Стресс-тесты", Status = "Warning", Title = "Warning", Detail = "ошибки" },
            },
            Sensors = new List<SensorItem>
            {
                new() { Hardware = "CPU", Name = "CPU Total", Value = 42.5, Unit = "%" },
            }
        };
    }

    [Fact]
    public void Html_Contains_Sensors_And_Verdict_Details()
    {
        var html = new ReportService().BuildHtml(Data());
        Assert.Contains("id=\"sensors\"", html);
        Assert.Contains("CPU Total", html);
        Assert.Contains("b-ok", html);
        Assert.Contains("Стресс-тесты", html);
    }

    [Fact]
    public void Markdown_Contains_Verdict_And_Sensors_Sections()
    {
        var md = new AiReportBuilder().BuildMarkdown(Data());
        Assert.Contains("## Вердикт", md);
        Assert.Contains("## Датчики", md);
        Assert.Contains("AIO-ST v1.0.0", md);
    }

    [Fact]
    public void Json_Contains_VerdictDetails_And_Sensors()
    {
        var json = new AiReportBuilder().BuildJson(Data());
        Assert.Contains("verdictDetails", json);
        Assert.Contains("sensors", json);
        Assert.Contains("\"kind\":\"Temperature\"", json);
    }
}
