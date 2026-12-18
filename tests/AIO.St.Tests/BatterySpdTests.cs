using System.Collections.Generic;
using System.Linq;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;
using Xunit;

namespace AIO.St.Tests;

public class BatterySpdTests
{
    private static Dictionary<string, object?> BatteryRow() => new()
    {
        ["Name"] = "BAT0",
        ["DeviceID"] = "Battery 0",
        ["EstimatedChargeRemaining"] = (ushort)73,
        ["BatteryStatus"] = (ushort)2,
        ["DesignVoltage"] = (uint)11400,
    };

    private static Dictionary<string, object?> PortableRow() => new()
    {
        ["Name"] = "DELL J0PGR31",
        ["Manufacturer"] = "SMP",
        ["DesignCapacity"] = (uint)60000,
        ["FullChargeCapacity"] = (uint)27000,
        ["DeviceID"] = "Battery 0",
    };

    private static Dictionary<string, object?> RamRow(string locator, string bank, long capacity, int speed, int configured, int smbios) => new()
    {
        ["DeviceLocator"] = locator,
        ["BankLabel"] = bank,
        ["Capacity"] = capacity,
        ["Speed"] = speed,
        ["ConfiguredClockSpeed"] = configured,
        ["Manufacturer"] = "Kingston",
        ["PartNumber"] = "KF556C40BB-16",
        ["SerialNumber"] = "1234ABCD",
        ["SMBIOSMemoryType"] = smbios,
    };

    // ---------------------------------------------------------------- battery

    [Fact]
    public void Battery_Health_IsFullOverDesign_AndWearIsComplement()
    {
        Assert.Equal(45.0, BatteryMemoryParser.CalculateHealthPct(60000, 27000));
        Assert.Equal(100.0, BatteryMemoryParser.CalculateHealthPct(50000, 50000));
        Assert.Equal(100.0, BatteryMemoryParser.CalculateHealthPct(50000, 52000)); // clamp > 100
        Assert.Null(BatteryMemoryParser.CalculateHealthPct(0, 27000));
        Assert.Null(BatteryMemoryParser.CalculateHealthPct(60000, 0));
    }

    [Fact]
    public void Battery_Parse_FillsAllFields_AndWearOver50()
    {
        var info = BatteryMemoryParser.ParseBattery(BatteryRow(), PortableRow());

        Assert.True(info.Present);
        Assert.Equal("DELL J0PGR31", info.Name);
        Assert.Equal("SMP", info.Manufacturer);
        Assert.Equal(73, info.ChargePct);
        Assert.Equal("Питание от сети", info.Status);
        Assert.Equal(2, info.StatusCode);
        Assert.Equal(60000, info.DesignCapacity);
        Assert.Equal(27000, info.FullChargeCapacity);
        Assert.Equal(45.0, info.HealthPct);
        Assert.Equal(55.0, info.WearPct);
        Assert.Equal(11.4, info.Voltage);
    }

    [Fact]
    public void Battery_Absent_IsNotPresent_AndDoesNotThrow()
    {
        var info = BatteryMemoryParser.ParseBattery(null, null);

        Assert.False(info.Present);
        Assert.Equal("", info.Name);
        Assert.Null(info.ChargePct);
        Assert.Null(info.HealthPct);
        Assert.Null(info.WearPct);
        Assert.Null(info.Voltage);
        Assert.Equal(0, info.DesignCapacity);

        var empty = BatteryMemoryParser.ParseBattery(new Dictionary<string, object?>(), new Dictionary<string, object?>());
        Assert.False(empty.Present);
    }

    [Fact]
    public void Battery_WithoutPortableBattery_HasNoHealth()
    {
        var info = BatteryMemoryParser.ParseBattery(BatteryRow(), null);

        Assert.True(info.Present);
        Assert.Equal("BAT0", info.Name);
        Assert.Null(info.HealthPct);
        Assert.Null(info.WearPct);
    }

    [Fact]
    public void Battery_StatusCodes_Decoded()
    {
        Assert.Equal("Заряжается", BatteryMemoryParser.DecodeBatteryStatus(6));
        Assert.Equal("Полностью заряжена", BatteryMemoryParser.DecodeBatteryStatus(3));
        Assert.Equal("", BatteryMemoryParser.DecodeBatteryStatus(99));
    }

    // ---------------------------------------------------------------- SPD / RAM

    [Theory]
    [InlineData(20, "DDR")]
    [InlineData(24, "DDR3")]
    [InlineData(26, "DDR4")]
    [InlineData(34, "DDR5")]
    [InlineData(0, "")]
    [InlineData(99, "")]
    public void SmbiosMemoryType_Decoded(int code, string expected)
    {
        Assert.Equal(expected, BatteryMemoryParser.DecodeSmbiosMemoryType(code));
    }

    [Fact]
    public void RamModule_Parse_ReadsAllFields_AndTimingsUnavailable()
    {
        long capacity = 16L * 1073741824L;
        var m = BatteryMemoryParser.ParseRamModule(RamRow("DIMM 0", "BANK 0", capacity, 5600, 5200, 34), 0);

        Assert.Equal("DIMM 0", m.DeviceLocator);
        Assert.Equal("BANK 0", m.BankLabel);
        Assert.Equal(16, m.CapacityGb);
        Assert.Equal(5600, m.Speed);
        Assert.Equal(5200, m.ConfiguredClockSpeed);
        Assert.Equal("Kingston", m.Manufacturer);
        Assert.Equal("KF556C40BB-16", m.PartNumber);
        Assert.Equal("1234ABCD", m.SerialNumber);
        Assert.Equal(34, m.SmbiosMemoryType);
        Assert.Equal("DDR5", m.MemoryType);
        Assert.Equal("", m.Timings);
        Assert.Contains("SMBus", BatteryMemoryParser.TimingsUnavailable);
    }

    [Fact]
    public void RamSummary_ReportsCountTotalAndMode()
    {
        long gb = 1073741824L;
        var modules = new[]
        {
            BatteryMemoryParser.ParseRamModule(RamRow("DIMM 0", "BANK 0", 16 * gb, 5600, 5600, 34), 0),
            BatteryMemoryParser.ParseRamModule(RamRow("DIMM 1", "BANK 1", 16 * gb, 5600, 5600, 34), 1),
        };

        string summary = BatteryMemoryParser.FormatRamSummary(modules);
        Assert.Equal("Модулей: 2, суммарно 32 ГБ, режим DDR5-5600", summary);
    }

    [Fact]
    public void RamSummary_UsesConfiguredClock_AndFallsBackToRated()
    {
        long gb = 1073741824L;
        var one = new[]
        {
            BatteryMemoryParser.ParseRamModule(RamRow("DIMM 0", "BANK 0", 8 * gb, 3200, 2933, 26), 0),
        };
        Assert.Equal("Модулей: 1, суммарно 8 ГБ, режим DDR4-2933", BatteryMemoryParser.FormatRamSummary(one));

        var noConfigured = new[]
        {
            new RamModuleInfo { DeviceLocator = "DIMM 0", CapacityGb = 8, Speed = 3200, ConfiguredClockSpeed = 0, MemoryType = "DDR4" },
        };
        Assert.Equal("Модулей: 1, суммарно 8 ГБ, режим DDR4-3200", BatteryMemoryParser.FormatRamSummary(noConfigured));
    }

    // ---------------------------------------------------------------- verdict

    private static HardwareInfo HwWithBattery(double? health)
    {
        return new HardwareInfo
        {
            BatteryInfo = new BatteryInfo
            {
                Present = true,
                Name = "Test Battery",
                HealthPct = health,
            }
        };
    }

    private static List<VerdictItem> Eval(HardwareInfo hw)
    {
        var svc = new VerdictService();
        return svc.Evaluate(hw, new List<SmartInfo>(), new EventSummary(), null, null, null);
    }

    [Fact]
    public void Verdict_BatteryWearOver50_IsWarning()
    {
        var items = Eval(HwWithBattery(40.0)); // wear 60%
        var item = Assert.Single(items.Where(i => i.Area == VerdictService.AreaBattery));
        Assert.Equal(VerdictStatus.Warning, item.Status);
        Assert.Contains("60", item.Detail);
    }

    [Fact]
    public void Verdict_BatteryHealthy_IsOk_AndAbsent_IsSkipped()
    {
        var healthy = Eval(HwWithBattery(90.0));
        var item = Assert.Single(healthy.Where(i => i.Area == VerdictService.AreaBattery));
        Assert.Equal(VerdictStatus.Ok, item.Status);

        var desktop = Eval(new HardwareInfo());
        Assert.DoesNotContain(desktop, i => i.Area == VerdictService.AreaBattery);
    }

    // ---------------------------------------------------------------- reports

    private static ReportData DataWithBatteryAndRam()
    {
        long gb = 1073741824L;
        return new ReportData
        {
            Hardware = new HardwareInfo
            {
                HostName = "TEST-PC",
                RamTotalGb = 16,
                RamModules = "DIMM 0: 16 GB Kingston 5600",
                RamSummary = "Модулей: 1, суммарно 16 ГБ, режим DDR5-5600",
                RamModuleList = new List<RamModuleInfo>
                {
                    BatteryMemoryParser.ParseRamModule(RamRow("DIMM 0", "BANK 0", 16 * gb, 5600, 5600, 34), 0)
                },
                BatteryInfo = BatteryMemoryParser.ParseBattery(BatteryRow(), PortableRow()),
            }
        };
    }

    [Fact]
    public void HtmlReport_ContainsBatteryAndRamSections()
    {
        string html = new ReportService().BuildHtml(DataWithBatteryAndRam());

        Assert.Contains("id=\"battery\"", html);
        Assert.Contains("Батарея", html);
        Assert.Contains("55 %", html);                 // wear
        Assert.Contains("мВт", html);
        Assert.Contains("Модули памяти", html);
        Assert.Contains("DDR5", html);
        Assert.Contains("KF556C40BB-16", html);
        Assert.Contains("Модулей: 1, суммарно 16 ГБ, режим DDR5-5600", html);
        Assert.Contains("тайминги недоступны (нужен SMBus)", html);
    }

    [Fact]
    public void HtmlReport_OmitsBatterySection_WhenNotPresent()
    {
        string html = new ReportService().BuildHtml(new ReportData { Hardware = new HardwareInfo() });

        Assert.DoesNotContain("id=\"battery\"", html);
        Assert.DoesNotContain("Батарея", html);
        Assert.DoesNotContain("Модули памяти", html);
    }

    [Fact]
    public void JsonReport_ContainsBatteryAndRamModuleData()
    {
        string json = new AiReportBuilder().BuildJson(DataWithBatteryAndRam());

        Assert.Contains("\"battery\":{", json);
        Assert.Contains("\"present\":true", json);
        Assert.Contains("\"healthPct\":45", json);
        Assert.Contains("\"wearPct\":55", json);
        Assert.Contains("\"chargePct\":73", json);
        Assert.Contains("\"ramSummary\":\"Модулей: 1, суммарно 16 ГБ, режим DDR5-5600\"", json);
        Assert.Contains("\"ramModulesList\":[{", json);
        Assert.Contains("\"memoryType\":\"DDR5\"", json);
        Assert.Contains("\"configuredClockSpeed\":5600", json);
        Assert.Contains("\"partNumber\":\"KF556C40BB-16\"", json);
    }

    [Fact]
    public void JsonReport_Desktop_HasBatteryPresentFalse()
    {
        string json = new AiReportBuilder().BuildJson(new ReportData { Hardware = new HardwareInfo() });

        Assert.Contains("\"battery\":{", json);
        Assert.Contains("\"present\":false", json);
    }

    [Fact]
    public void MarkdownReport_ContainsBatteryAndRamSections()
    {
        string md = new AiReportBuilder().BuildMarkdown(DataWithBatteryAndRam());

        Assert.Contains("## Батарея", md);
        Assert.Contains("Износ", md);
        Assert.Contains("55 %", md);
        Assert.Contains("### Модули памяти", md);
        Assert.Contains("DDR5", md);
        Assert.Contains("тайминги недоступны (нужен SMBus)", md);
    }

    [Fact]
    public void MarkdownReport_Desktop_HasNoBatterySection()
    {
        string md = new AiReportBuilder().BuildMarkdown(new ReportData { Hardware = new HardwareInfo() });

        Assert.DoesNotContain("## Батарея", md);
    }
}
