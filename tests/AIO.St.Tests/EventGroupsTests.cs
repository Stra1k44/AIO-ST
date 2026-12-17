using System;
using System.Collections.Generic;
using System.Text.Json;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class EventGroupsTests
{
    private static ReportData SampleData()
    {
        return new ReportData
        {
            Generated = new DateTime(2026, 1, 2, 3, 4, 5),
            Hardware = new HardwareInfo { HostName = "TEST-HOST" },
            Events = new EventSummary
            {
                TotalErrors = 3,
                TotalWarnings = 5,
                WheaErrors = 1,
                TopProviders = new List<string> { "Microsoft-Windows-CAPI2: 4", "WHEA-Logger: 1" },
                Groups = new List<EventGroup>
                {
                    new()
                    {
                        Provider = "Microsoft-Windows-CAPI2",
                        Count = 4,
                        Errors = 2,
                        Warnings = 2,
                        Explanation = "Сертификаты и ключи Windows (PFX): ошибка разбора — обычно безвредно",
                        Sample = "Failed to retrieve certificate",
                    },
                    new()
                    {
                        Provider = "WHEA-Logger",
                        Count = 1,
                        Errors = 1,
                        Warnings = 0,
                        Explanation = "Аппаратные ошибки (WHEA) — требуют внимания",
                        Sample = "A fatal hardware error has occurred.",
                    },
                },
                Items = new List<EventItem>
                {
                    new()
                    {
                        Time = new DateTime(2026, 1, 2, 3, 0, 0),
                        Provider = "WHEA-Logger",
                        Id = 17,
                        Level = 1,
                        Message = "A fatal hardware error has occurred.",
                    },
                },
            },
        };
    }

    [Fact]
    public void Collect_Does_Not_Throw_And_Returns_Grouped_Summary()
    {
        var service = new EventLogService();
        var summary = service.Collect(1);

        Assert.NotNull(summary);
        Assert.NotNull(summary.TopProviders);
        Assert.NotNull(summary.Groups);
        Assert.NotNull(summary.Items);
        Assert.True(summary.WheaErrors >= 0);
        Assert.True(summary.Groups.Count <= 8);

        foreach (var g in summary.Groups)
        {
            Assert.NotNull(g);
            Assert.False(string.IsNullOrWhiteSpace(g.Provider));
            Assert.True(g.Count >= 1);
            Assert.True(g.Errors + g.Warnings <= g.Count);
            Assert.False(string.IsNullOrWhiteSpace(g.Explanation));
            Assert.True((g.Sample ?? "").Length <= 200);
        }
    }

    [Theory]
    [InlineData("Microsoft-Windows-CAPI2", "Сертификаты и ключи Windows")]
    [InlineData("APCPBEAgent", "ИБП APC")]
    [InlineData("Group Policy Printers", "Доменная политика")]
    [InlineData("DCOM", "COM-активация")]
    [InlineData("Microsoft-Windows-DNS-Client", "DNS")]
    [InlineData(".NET Runtime", ".NET")]
    [InlineData("WHEA-Logger", "WHEA")]
    [InlineData("Some-Other-Provider", "Прочие события Windows")]
    public void ExplainProvider_Returns_Expected_Explanation(string provider, string expectedPart)
    {
        string explanation = EventLogService.ExplainProvider(provider);
        Assert.Contains(expectedPart, explanation);
    }

    [Fact]
    public void EventSummary_With_Groups_And_WheaErrors_Is_Serializable()
    {
        var summary = SampleData().Events!;
        var json = JsonSerializer.Serialize(summary, new JsonSerializerOptions
        {
            IncludeFields = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });

        Assert.Contains("WheaErrors", json);
        Assert.Contains("Groups", json);
        Assert.Contains("Microsoft-Windows-CAPI2", json);
        Assert.Contains("Сертификаты и ключи Windows", json);
    }

    [Fact]
    public void Html_Report_Contains_Whea_Line_And_Event_Groups_Table()
    {
        IReportService service = new ReportService();
        var html = service.BuildHtml(SampleData());

        Assert.Contains("Аппаратные ошибки WHEA", html);
        Assert.Contains("WHEA", html);
        Assert.Contains("Группы событий", html);
        Assert.Contains("Microsoft-Windows-CAPI2", html);
        Assert.Contains("Сертификаты и ключи Windows", html);
        Assert.Contains("Кол-во", html);
        Assert.Contains("Пояснение", html);
        Assert.Contains("Пример", html);
    }

    [Fact]
    public void Markdown_Report_Contains_Whea_And_Event_Groups()
    {
        IAiReportBuilder builder = new AiReportBuilder();
        var md = builder.BuildMarkdown(SampleData());

        Assert.Contains("WHEA: 1", md);
        Assert.Contains("Группы событий", md);
        Assert.Contains("Microsoft-Windows-CAPI2", md);
        Assert.Contains("Сертификаты и ключи Windows", md);
    }

    [Fact]
    public void Json_Report_Contains_Events_WheaErrors_And_Groups()
    {
        IAiReportBuilder builder = new AiReportBuilder();
        var json = builder.BuildJson(SampleData());

        using var doc = JsonDocument.Parse(json);
        var events = doc.RootElement.GetProperty("events");

        Assert.Equal(1, events.GetProperty("wheaErrors").GetInt32());
        var groups = events.GetProperty("groups");
        Assert.Equal(JsonValueKind.Array, groups.ValueKind);
        Assert.Equal(2, groups.GetArrayLength());

        var first = groups[0];
        Assert.Equal("Microsoft-Windows-CAPI2", first.GetProperty("provider").GetString());
        Assert.Equal(4, first.GetProperty("count").GetInt32());
        Assert.Equal(2, first.GetProperty("errors").GetInt32());
        Assert.Equal(2, first.GetProperty("warnings").GetInt32());
        Assert.Contains("Сертификаты", first.GetProperty("explanation").GetString());
        Assert.Equal("Failed to retrieve certificate", first.GetProperty("sample").GetString());
    }
}
