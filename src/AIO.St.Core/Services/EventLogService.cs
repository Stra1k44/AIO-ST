using System.Diagnostics;
using System.Text;
using AIO.St.Core.Models;

#pragma warning disable CA1416 // Windows event log is Windows-only by design

namespace AIO.St.Core.Services;

/// <summary>
/// Reads the System and Application event logs for the last N days
/// (Error / Critical / Warning only) and aggregates them.
/// Level: 1 = Error, 2 = Critical, 3 = Warning.
/// </summary>
public sealed class EventLogService : IEventLogService
{
    public const int LevelError = 1;
    public const int LevelCritical = 2;
    public const int LevelWarning = 3;

    private static readonly string[] Logs = { "System", "Application" };
    private const int MaxMessageLength = 300;
    private const int MaxItems = 30;
    private const int MaxTopProviders = 5;
    private const int MaxGroups = 8;
    private const int MaxSampleLength = 200;
    private const int MaxScanPerLog = 60000;

    private sealed class ProviderStats
    {
        public int Count;
        public int Errors;
        public int Warnings;
        public string Sample = "";
    }

    /// <summary>
    /// Human-readable explanation for a known noisy/important event provider.
    /// </summary>
    public static string ExplainProvider(string? provider)
    {
        string p = provider ?? "";
        if (p.IndexOf("WHEA", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Аппаратные ошибки (WHEA) — требуют внимания";
        if (p.IndexOf("CAPI2", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Сертификаты и ключи Windows (PFX): ошибка разбора — обычно безвредно";
        if (p.IndexOf("APCPBEAgent", StringComparison.OrdinalIgnoreCase) >= 0)
            return "ИБП APC (PowerChute): сообщения о напряжении в электросети (AVR Boost)";
        if (p.IndexOf("Group Policy Printers", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Доменная политика: подключение сетевого принтера";
        if (p.IndexOf("DCOM", StringComparison.OrdinalIgnoreCase) >= 0)
            return "COM-активация/разрешения — стандартный шум Windows, безвредно";
        if (p.IndexOf("DNS-Client", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Регистрация имени ПК в DNS (публичный/доменный DNS) — безвредно";
        if (p.IndexOf(".NET Runtime", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Приложение .NET завершилось с ошибкой";
        return "Прочие события Windows";
    }

    public EventSummary Collect(int days = 7)
    {
        var summary = new EventSummary();
        if (days <= 0) days = 7;

        DateTime cutoff;
        try { cutoff = DateTime.Now.AddDays(-days); }
        catch { cutoff = DateTime.MinValue; }

        var providerStats = new Dictionary<string, ProviderStats>(StringComparer.OrdinalIgnoreCase);
        var items = new List<EventItem>();

        foreach (var logName in Logs)
        {
            try { CollectLog(logName, cutoff, summary, providerStats, items); }
            catch (Exception ex) { Warn(logName, ex); }
        }

        try
        {
            summary.TopProviders = providerStats
                .OrderByDescending(kv => kv.Value.Count)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Take(MaxTopProviders)
                .Select(kv => kv.Key + ": " + kv.Value.Count.ToString())
                .ToList();
        }
        catch { summary.TopProviders = new List<string>(); }

        try
        {
            summary.Groups = providerStats
                .OrderByDescending(kv => kv.Value.Count)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Take(MaxGroups)
                .Select(kv => new EventGroup
                {
                    Provider = kv.Key,
                    Count = kv.Value.Count,
                    Errors = kv.Value.Errors,
                    Warnings = kv.Value.Warnings,
                    Explanation = ExplainProvider(kv.Key),
                    Sample = kv.Value.Sample ?? "",
                })
                .ToList();
        }
        catch { summary.Groups = new List<EventGroup>(); }

        try
        {
            summary.Items = items
                .OrderByDescending(i => i.Time)
                .Take(MaxItems)
                .ToList();
        }
        catch { summary.Items = items.Take(MaxItems).ToList(); }

        return summary;
    }

    private static void CollectLog(string logName, DateTime cutoff, EventSummary summary,
        Dictionary<string, ProviderStats> providerStats, List<EventItem> items)
    {
        EventLog? log = null;
        try
        {
            log = new EventLog(logName, ".");
            EventLogEntryCollection entries;
            try { entries = log.Entries; }
            catch (Exception ex) { Warn(logName + ".Entries", ex); return; }

            int count;
            try { count = entries.Count; }
            catch (Exception ex) { Warn(logName + ".Count", ex); return; }

            int scanned = 0;
            for (int i = count - 1; i >= 0 && scanned < MaxScanPerLog; i--)
            {
                EventLogEntry entry;
                try { entry = entries[i]; }
                catch { continue; }
                if (entry == null) continue;
                scanned++;

                DateTime time;
                try { time = entry.TimeGenerated; }
                catch { continue; }

                // Entries are chronological; once we are older than the window we can stop.
                if (time < cutoff) break;

                EventLogEntryType type;
                try { type = entry.EntryType; }
                catch { continue; }

                int level;
                if (type == EventLogEntryType.Error) level = LevelError;
                else if (type == EventLogEntryType.Warning) level = LevelWarning;
                else continue;

                if (type == EventLogEntryType.Error) summary.TotalErrors++;
                else summary.TotalWarnings++;

                string provider = "";
                try { provider = entry.Source ?? ""; } catch { }
                if (provider.Length == 0) provider = "Unknown";

                if (level == LevelError && provider.IndexOf("WHEA", StringComparison.OrdinalIgnoreCase) >= 0)
                    summary.WheaErrors++;

                string message = "";
                try { message = CleanMessage(entry.Message); } catch { }

                ProviderStats stats;
                if (!providerStats.TryGetValue(provider, out stats!))
                {
                    stats = new ProviderStats();
                    providerStats[provider] = stats;
                }
                stats.Count++;
                if (level == LevelError) stats.Errors++;
                else stats.Warnings++;
                if (stats.Sample.Length == 0 && message.Length > 0)
                {
                    stats.Sample = message.Length > MaxSampleLength
                        ? message.Substring(0, MaxSampleLength)
                        : message;
                }

                if (items.Count < 5000)
                {
                    int id = 0;
                    try { id = unchecked((int)(entry.InstanceId & 0xFFFF)); } catch { }

                    items.Add(new EventItem
                    {
                        Time = time,
                        Provider = provider,
                        Id = id,
                        Level = level,
                        Message = message
                    });
                }
            }
        }
        catch (Exception ex) { Warn(logName, ex); }
        finally
        {
            if (log != null)
            {
                try { log.Close(); } catch { }
                try { log.Dispose(); } catch { }
            }
        }
    }

    private static string CleanMessage(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        bool prevSpace = false;
        foreach (char c in raw)
        {
            char ch = c;
            if (ch == '\r' || ch == '\n' || ch == '\t') ch = ' ';
            if (ch == ' ')
            {
                if (prevSpace) continue;
                prevSpace = true;
            }
            else prevSpace = false;
            sb.Append(ch);
        }
        var s = sb.ToString().Trim();
        if (s.Length > MaxMessageLength) s = s.Substring(0, MaxMessageLength) + "...";
        return s;
    }

    private static void Warn(string where, Exception ex)
    {
        try { System.Diagnostics.Debug.WriteLine("[AIO-ST] EventLogService " + where + ": " + ex.Message); }
        catch { }
    }
}
