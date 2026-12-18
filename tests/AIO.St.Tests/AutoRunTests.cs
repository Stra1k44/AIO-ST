using System;
using System.IO;
using System.Text;
using AIO.St.App.Services;
using Xunit;

namespace AIO.St.Tests;

public class AutoRunTests
{
    // ------------------------------------------------------------------ TryParseTime

    [Theory]
    [InlineData("03:00", "03:00")]
    [InlineData("3:05", "03:05")]
    [InlineData(" 23:59 ", "23:59")]
    [InlineData("00:00", "00:00")]
    [InlineData("7:5", null)]
    [InlineData("07:05", "07:05")]
    [InlineData("19:30", "19:30")]
    public void TryParseTime_Valid_ReturnsNormalized(string input, string? expected)
    {
        bool ok = AutoRunService.TryParseTime(input, out var time);
        if (expected is null)
        {
            Assert.False(ok);
            Assert.Equal(string.Empty, time);
        }
        else
        {
            Assert.True(ok);
            Assert.Equal(expected, time);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("24:00")]
    [InlineData("25:10")]
    [InlineData("12:60")]
    [InlineData("12:5")]
    [InlineData("12")]
    [InlineData("ab:cd")]
    [InlineData("-1:00")]
    [InlineData("12:00:00")]
    [InlineData("1:2:3")]
    [InlineData("12.30")]
    public void TryParseTime_Invalid_ReturnsFalse(string? input)
    {
        Assert.False(AutoRunService.TryParseTime(input, out var time));
        Assert.Equal(string.Empty, time);
    }

    // ------------------------------------------------------------------ BuildCreateArgs

    [Fact]
    public void BuildCreateArgs_ExactCommandLine()
    {
        string args = AutoRunService.BuildCreateArgs("03:30", @"C:\Apps\AIO-ST\AIO-ST.exe");

        Assert.Equal(
            "/Create /TN \"AIO-ST Autotest\" /TR \"\\\"C:\\Apps\\AIO-ST\\AIO-ST.exe\\\" --autorun\" /SC DAILY /ST 03:30 /RL HIGHEST /F",
            args);
    }

    [Fact]
    public void BuildCreateArgs_ContainsRequiredSwitches()
    {
        string args = AutoRunService.BuildCreateArgs("23:05", @"C:\Tools\AIO-ST.exe");

        Assert.Contains("/Create", args);
        Assert.Contains("/TN \"AIO-ST Autotest\"", args);
        Assert.Contains("/TR \"\\\"C:\\Tools\\AIO-ST.exe\\\" --autorun\"", args);
        Assert.Contains("/SC DAILY", args);
        Assert.Contains("/ST 23:05", args);
        Assert.Contains("/RL HIGHEST", args);
        Assert.EndsWith("/F", args);
    }

    [Fact]
    public void BuildCreateArgs_NormalizesTimeAndTrimsQuotes()
    {
        string args = AutoRunService.BuildCreateArgs(" 7:05 ", "\"C:\\AIO-ST\\AIO-ST.exe\"");

        Assert.Contains("/ST 07:05", args);
        Assert.Contains("/TR \"\\\"C:\\AIO-ST\\AIO-ST.exe\\\" --autorun\"", args);
        Assert.DoesNotContain("\"\"C:", args);
    }

    [Theory]
    [InlineData("24:00")]
    [InlineData("abc")]
    [InlineData("")]
    public void BuildCreateArgs_InvalidTime_Throws(string time)
    {
        Assert.Throws<ArgumentException>(() => AutoRunService.BuildCreateArgs(time, @"C:\AIO-ST.exe"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    public void BuildCreateArgs_EmptyExe_Throws(string exe)
    {
        Assert.Throws<ArgumentException>(() => AutoRunService.BuildCreateArgs("03:00", exe));
    }

    // ------------------------------------------------------------------ delete / query args

    [Fact]
    public void BuildDeleteArgs_Exact()
    {
        Assert.Equal("/Delete /TN \"AIO-ST Autotest\" /F", AutoRunService.BuildDeleteArgs());
    }

    [Fact]
    public void BuildQueryArgs_Exact()
    {
        Assert.Equal("/Query /TN \"AIO-ST Autotest\"", AutoRunService.BuildQueryArgs());
        Assert.Equal("/Query /TN \"AIO-ST Autotest\" /XML", AutoRunService.BuildXmlQueryArgs());
    }

    [Fact]
    public void TaskName_IsExpected()
    {
        Assert.Equal("AIO-ST Autotest", AutoRunService.TaskName);
    }

    // ------------------------------------------------------------------ ParseStartTimeFromXml

    [Fact]
    public void ParseStartTimeFromXml_ReadsStartBoundary()
    {
        string xml = """
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers>
                <CalendarTrigger>
                  <StartBoundary>2026-12-18T04:45:00</StartBoundary>
                  <Enabled>true</Enabled>
                  <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
                </CalendarTrigger>
              </Triggers>
            </Task>
            """;

        Assert.Equal("04:45", AutoRunService.ParseStartTimeFromXml(xml));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<Task></Task>")]
    [InlineData("<StartBoundary>2026-12-18T29:99:00</StartBoundary>")]
    public void ParseStartTimeFromXml_MissingOrInvalid_ReturnsNull(string? xml)
    {
        Assert.Null(AutoRunService.ParseStartTimeFromXml(xml));
    }

    // ------------------------------------------------------------------ misc helpers

    [Fact]
    public void ResolveReportDir_FallsBackToLogDir()
    {
        Assert.Equal(@"C:\AIO-ST\log", AutoRunService.ResolveReportDir(null, @"C:\AIO-ST\log"));
        Assert.Equal(@"C:\AIO-ST\log", AutoRunService.ResolveReportDir("  ", @"C:\AIO-ST\log"));
        Assert.Equal(@"D:\Reports", AutoRunService.ResolveReportDir(@" D:\Reports ", @"C:\AIO-ST\log"));
    }

    [Fact]
    public void AppendLog_WritesTimestampedLines()
    {
        string dir = Path.Combine(Path.GetTempPath(), "aiost-autorun-tests-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "autorun.log");
        try
        {
            AutoRunService.AppendLog(path, "first line");
            AutoRunService.AppendLog(path, "second line");

            Assert.True(File.Exists(path));
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            Assert.Equal(2, lines.Length);
            Assert.StartsWith("[", lines[0]);
            Assert.EndsWith("first line", lines[0]);
            Assert.EndsWith("second line", lines[1]);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void AppendLog_EmptyInputs_DoNotCreateFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "aiost-autorun-tests-" + Guid.NewGuid().ToString("N") + ".log");
        AutoRunService.AppendLog(path, "");
        AutoRunService.AppendLog("", "x");
        Assert.False(File.Exists(path));
    }
}
