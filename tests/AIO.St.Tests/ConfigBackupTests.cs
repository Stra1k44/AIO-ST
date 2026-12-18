using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class ConfigBackupTests
{
    private static ConfigBackupData SampleBackup() => new()
    {
        Format = ConfigBackupStore.FormatId,
        Version = ConfigBackupStore.FormatVersion,
        CreatedUtc = new DateTime(2026, 12, 18, 9, 30, 0, DateTimeKind.Utc),
        Settings = new ConfigBackupSettings
        {
            PollIntervalMs = 2000,
            AlertsEnabled = false,
            CpuTempLimitC = 92.5,
            GpuTempLimitC = 77.5,
            ReportDir = @"D:\Отчёты\AIO-ST",
            WebDashEnabled = true,
            WebDashPort = 8123,
            WebDashToken = "s3cr3t-token-123",
            Language = "en"
        },
        Profiles = new List<ConfigBackupProfile>
        {
            new()
            {
                Name = "Ночной прогон",
                Kind = "Cpu",
                DurationSec = 3600,
                MaxTempC = 90,
                MaxGpuTempC = 0,
                Threads = 8,
                StopOnFirstError = true,
                Mode = "Extreme",
                LoadType = "Variable"
            },
            new()
            {
                Name = "GPU quick",
                Kind = "GpuD3D11",
                DurationSec = 180,
                MaxTempC = 85,
                MaxGpuTempC = 80,
                Threads = 0,
                StopOnFirstError = false,
                Mode = "Normal",
                LoadType = "Steady"
            }
        },
        MonitorSlots = new List<string> { "cpu/temperature/package", "gpu/load/total", "fan/0" }
    };

    [Fact]
    public void RoundTrip_PreservesAllSettingsProfilesAndSlots()
    {
        var original = SampleBackup();

        var json = ConfigBackupStore.Serialize(original);
        var ok = ConfigBackupStore.TryDeserialize(json, out var restored, out var error);

        Assert.True(ok, error);
        Assert.Equal(string.Empty, error);
        Assert.Equal(original.Format, restored.Format);
        Assert.Equal(original.Version, restored.Version);
        Assert.Equal(original.CreatedUtc, restored.CreatedUtc);

        Assert.Equal(original.Settings.PollIntervalMs, restored.Settings.PollIntervalMs);
        Assert.Equal(original.Settings.AlertsEnabled, restored.Settings.AlertsEnabled);
        Assert.Equal(original.Settings.CpuTempLimitC, restored.Settings.CpuTempLimitC);
        Assert.Equal(original.Settings.GpuTempLimitC, restored.Settings.GpuTempLimitC);
        Assert.Equal(original.Settings.ReportDir, restored.Settings.ReportDir);
        Assert.Equal(original.Settings.WebDashEnabled, restored.Settings.WebDashEnabled);
        Assert.Equal(original.Settings.WebDashPort, restored.Settings.WebDashPort);
        Assert.Equal(original.Settings.WebDashToken, restored.Settings.WebDashToken);
        Assert.Equal(original.Settings.Language, restored.Settings.Language);

        Assert.Equal(original.Profiles.Count, restored.Profiles.Count);
        for (var i = 0; i < original.Profiles.Count; i++)
        {
            var a = original.Profiles[i];
            var b = restored.Profiles[i];
            Assert.Equal(a.Name, b.Name);
            Assert.Equal(a.Kind, b.Kind);
            Assert.Equal(a.DurationSec, b.DurationSec);
            Assert.Equal(a.MaxTempC, b.MaxTempC);
            Assert.Equal(a.MaxGpuTempC, b.MaxGpuTempC);
            Assert.Equal(a.Threads, b.Threads);
            Assert.Equal(a.StopOnFirstError, b.StopOnFirstError);
            Assert.Equal(a.Mode, b.Mode);
            Assert.Equal(a.LoadType, b.LoadType);
        }

        Assert.Equal(original.MonitorSlots, restored.MonitorSlots);
    }

    [Fact]
    public void Serialize_UsesStablePropertyNamesAndKeepsCyrillicReadable()
    {
        var json = ConfigBackupStore.Serialize(SampleBackup());

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(ConfigBackupStore.FormatId, root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("version").GetInt32());

        var settings = root.GetProperty("settings");
        Assert.Equal(2000, settings.GetProperty("pollIntervalMs").GetInt32());
        Assert.False(settings.GetProperty("alertsEnabled").GetBoolean());
        Assert.Equal(92.5, settings.GetProperty("cpuTempLimitC").GetDouble());
        Assert.Equal(77.5, settings.GetProperty("gpuTempLimitC").GetDouble());
        Assert.Equal(@"D:\Отчёты\AIO-ST", settings.GetProperty("reportDir").GetString());
        Assert.True(settings.GetProperty("webDashEnabled").GetBoolean());
        Assert.Equal(8123, settings.GetProperty("webDashPort").GetInt32());
        Assert.Equal("s3cr3t-token-123", settings.GetProperty("webDashToken").GetString());
        Assert.Equal("en", settings.GetProperty("language").GetString());

        var profiles = root.GetProperty("profiles");
        Assert.Equal(2, profiles.GetArrayLength());
        var first = profiles[0];
        Assert.Equal("Ночной прогон", first.GetProperty("name").GetString());
        Assert.Equal("Cpu", first.GetProperty("kind").GetString());
        Assert.Equal(3600, first.GetProperty("durationSec").GetInt32());
        Assert.Equal(90, first.GetProperty("maxTempC").GetDouble());
        Assert.Equal(8, first.GetProperty("threads").GetInt32());
        Assert.True(first.GetProperty("stopOnFirstError").GetBoolean());
        Assert.Equal("Extreme", first.GetProperty("mode").GetString());
        Assert.Equal("Variable", first.GetProperty("loadType").GetString());

        var slots = root.GetProperty("monitorSlots");
        Assert.Equal(3, slots.GetArrayLength());
        Assert.Equal("cpu/temperature/package", slots[0].GetString());

        // Relaxed encoder: Cyrillic survives as text, not \uXXXX escapes.
        Assert.Contains("Ночной прогон", json);
        Assert.DoesNotContain("\\u041d", json);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    [InlineData("{")]
    [InlineData("not a json at all")]
    [InlineData("null")]
    [InlineData("[1, 2, 3]")]
    [InlineData("\"just a string\"")]
    [InlineData("42")]
    [InlineData("{\"settings\": 5}")]
    [InlineData("{\"settings\": {\"pollIntervalMs\": \"fast\"}}")]
    [InlineData("{\"profiles\": {\"not\": \"an array\"}}")]
    [InlineData("{\"monitorSlots\": \"cpu\"}")]
    [InlineData("{\"format\": \"aio-st-config-backup\", \"settings\": {")]
    public void TryDeserialize_MalformedJson_ReturnsFalseWithoutThrowing(string? json)
    {
        var ok = ConfigBackupStore.TryDeserialize(json, out _, out var error);

        Assert.False(ok);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("{\"hello\":\"world\"}")]
    [InlineData("{\"settings\":{\"pollIntervalMs\":1000}}")]
    [InlineData("{\"format\":\"\"}")]
    [InlineData("{\"format\":123}")]
    [InlineData("{\"format\":null}")]
    public void TryDeserialize_MissingOrInvalidFormatMarker_ReturnsFalse(string json)
    {
        var ok = ConfigBackupStore.TryDeserialize(json, out _, out var error);

        Assert.False(ok);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void TryDeserialize_MissingSections_UsesDefaults()
    {
        const string json = "{\"format\":\"aio-st-config-backup\",\"settings\":{\"pollIntervalMs\":2000}}";

        var ok = ConfigBackupStore.TryDeserialize(json, out var data, out var error);

        Assert.True(ok, error);
        Assert.Equal(2000, data.Settings.PollIntervalMs);
        Assert.Equal(1000, new ConfigBackupSettings().PollIntervalMs); // sanity of model defaults
        Assert.True(data.Settings.AlertsEnabled);
        Assert.Equal(85, data.Settings.CpuTempLimitC);
        Assert.Equal(80, data.Settings.GpuTempLimitC);
        Assert.Equal(string.Empty, data.Settings.ReportDir);
        Assert.False(data.Settings.WebDashEnabled);
        Assert.Equal(8099, data.Settings.WebDashPort);
        Assert.Equal(string.Empty, data.Settings.WebDashToken);
        Assert.NotNull(data.Profiles);
        Assert.Empty(data.Profiles);
        Assert.NotNull(data.MonitorSlots);
        Assert.Empty(data.MonitorSlots);
    }

    [Fact]
    public void TryDeserialize_NullSections_AreCoalesced()
    {
        const string json = "{\"format\":\"aio-st-config-backup\",\"settings\":null,\"profiles\":null,\"monitorSlots\":null}";

        var ok = ConfigBackupStore.TryDeserialize(json, out var data, out var error);

        Assert.True(ok, error);
        Assert.NotNull(data.Settings);
        Assert.NotNull(data.Profiles);
        Assert.Empty(data.Profiles);
        Assert.NotNull(data.MonitorSlots);
        Assert.Empty(data.MonitorSlots);
    }

    [Fact]
    public void TryDeserialize_CaseInsensitiveNames_CommentsAndTrailingCommas()
    {
        const string json = """
        {
          // backup written by a newer user or hand-edited
          "FORMAT": "AIO-ST-CONFIG-BACKUP",
          "SETTINGS": {
            "PollIntervalMs": 500,
            "WebDashToken": "abc",
          },
          "PROFILES": [],
          "MonitorSlots": ["a", "b",],
        }
        """;

        var ok = ConfigBackupStore.TryDeserialize(json, out var data, out var error);

        Assert.True(ok, error);
        Assert.Equal(ConfigBackupStore.FormatId, data.Format, ignoreCase: true);
        Assert.Equal(500, data.Settings.PollIntervalMs);
        Assert.Equal("abc", data.Settings.WebDashToken);
        Assert.Equal(new[] { "a", "b" }, data.MonitorSlots);
    }

    [Fact]
    public void TryReadFile_RoundTripsThroughDisk()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aio-st-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "nested", "backup.json");
        try
        {
            var original = SampleBackup();
            ConfigBackupStore.WriteFile(path, original);

            Assert.True(File.Exists(path));
            var ok = ConfigBackupStore.TryReadFile(path, out var restored, out var error);
            Assert.True(ok, error);
            Assert.Equal(original.Settings.WebDashToken, restored.Settings.WebDashToken);
            Assert.Equal(original.Profiles.Select(p => p.Name), restored.Profiles.Select(p => p.Name));
            Assert.Equal(original.MonitorSlots, restored.MonitorSlots);

            // UTF-8 without BOM: first byte is '{'.
            var bytes = File.ReadAllBytes(path);
            Assert.Equal((byte)'{', bytes[0]);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void TryReadFile_MissingFile_ReturnsFalseWithError()
    {
        var path = Path.Combine(Path.GetTempPath(), "aio-st-tests", Guid.NewGuid().ToString("N") + ".json");

        var ok = ConfigBackupStore.TryReadFile(path, out _, out var error);

        Assert.False(ok);
        Assert.Contains("не найден", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryReadFile_MalformedFile_ReturnsFalseWithError()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aio-st-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "broken.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, "{ \"format\": \"aio-st-config-backup\", \"settings\": { ");

            var ok = ConfigBackupStore.TryReadFile(path, out _, out var error);

            Assert.False(ok);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
