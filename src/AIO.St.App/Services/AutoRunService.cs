using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace AIO.St.App.Services;

/// <summary>
/// Nightly scheduled auto-run via Windows Task Scheduler (schtasks.exe).
/// Creates/updates a daily task "AIO-ST Autotest" that launches the app with --autorun.
/// The pure helpers (time parsing, command-line building, XML time parsing, logging)
/// have no WPF dependencies and are covered by tests.
/// </summary>
public static class AutoRunService
{
    /// <summary>Name of the scheduled task in Windows Task Scheduler.</summary>
    public const string TaskName = "AIO-ST Autotest";

    /// <summary>Default schedule time (night, every day).</summary>
    public const string DefaultTime = "03:00";

    private const int SchtasksTimeoutMs = 15000;
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
    private static readonly Encoding? OemEncoding = ResolveOemEncoding();
    private static readonly Regex StartBoundaryTime = new Regex(
        @"<StartBoundary>[^<]*T(?<h>\d{2}):(?<m>\d{2})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // ------------------------------------------------------------------ time parsing

    /// <summary>
    /// Parses "HH:MM" (or "H:MM", whitespace tolerant) into the canonical "HH:MM"
    /// accepted by schtasks /ST. Rejects anything outside 00:00..23:59.
    /// </summary>
    public static bool TryParseTime(string? text, out string time)
    {
        time = string.Empty;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string s = text.Trim();
        int colon = s.IndexOf(':');
        if (colon <= 0 || colon != s.LastIndexOf(':')) return false;

        string hourPart = s.Substring(0, colon);
        string minutePart = s.Substring(colon + 1);
        if (hourPart.Length is < 1 or > 2 || minutePart.Length != 2) return false;
        foreach (char c in hourPart) if (c < '0' || c > '9') return false;
        foreach (char c in minutePart) if (c < '0' || c > '9') return false;

        if (!int.TryParse(hourPart, NumberStyles.None, CultureInfo.InvariantCulture, out int hour)) return false;
        if (!int.TryParse(minutePart, NumberStyles.None, CultureInfo.InvariantCulture, out int minute)) return false;
        if (hour is < 0 or > 23 || minute is < 0 or > 59) return false;

        time = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", hour, minute);
        return true;
    }

    // ------------------------------------------------------------------ command line building

    /// <summary>
    /// Builds the schtasks /Create argument string:
    /// /Create /TN "AIO-ST Autotest" /TR "\"exe\" --autorun" /SC DAILY /ST HH:MM /RL HIGHEST /F
    /// </summary>
    public static string BuildCreateArgs(string time, string exePath)
    {
        if (!TryParseTime(time, out string normalized))
            throw new ArgumentException("Time must be HH:MM (00:00..23:59).", nameof(time));

        string exe = NormalizeExePath(exePath);
        if (exe.Length == 0)
            throw new ArgumentException("Executable path is empty.", nameof(exePath));

        return "/Create /TN \"" + TaskName + "\" /TR \"\\\"" + exe + "\\\" --autorun\" /SC DAILY /ST "
               + normalized + " /RL HIGHEST /F";
    }

    /// <summary>Arguments for removing the scheduled task (/Delete /TN "AIO-ST Autotest" /F).</summary>
    public static string BuildDeleteArgs() => "/Delete /TN \"" + TaskName + "\" /F";

    /// <summary>Arguments for querying the scheduled task (/Query /TN "AIO-ST Autotest").</summary>
    public static string BuildQueryArgs() => "/Query /TN \"" + TaskName + "\"";

    /// <summary>Arguments for reading the task XML (language-independent way to get the start time).</summary>
    public static string BuildXmlQueryArgs() => "/Query /TN \"" + TaskName + "\" /XML";

    /// <summary>Executable that the scheduled task should launch: the current process exe, or the entry assembly.</summary>
    public static string ResolveExePath()
    {
        string? exe = null;
        try { exe = Environment.ProcessPath; } catch { }
        if (string.IsNullOrWhiteSpace(exe))
        {
            try { exe = Assembly.GetEntryAssembly()?.Location; } catch { }
        }
        return exe ?? string.Empty;
    }

    private static string NormalizeExePath(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return string.Empty;
        string exe = exePath.Trim();
        if (exe.Length >= 2 && exe[0] == '"' && exe[^1] == '"')
            exe = exe.Substring(1, exe.Length - 2).Trim();
        return exe;
    }

    /// <summary>Extracts the HH:MM start time from a Task Scheduler XML definition; null when not found.</summary>
    public static string? ParseStartTimeFromXml(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try
        {
            var m = StartBoundaryTime.Match(xml);
            if (!m.Success) return null;
            int hour = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture);
            int minute = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
            if (hour is < 0 or > 23 || minute is < 0 or > 59) return null;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", hour, minute);
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ schtasks operations

    /// <summary>Creates or replaces the daily auto-run task. Never throws; returns false with <paramref name="error"/>.</summary>
    public static bool CreateOrUpdateTask(string time, out string error) =>
        CreateOrUpdateTask(time, ResolveExePath(), out error);

    public static bool CreateOrUpdateTask(string time, string? exePath, out string error)
    {
        error = string.Empty;
        string args;
        try
        {
            args = BuildCreateArgs(time, string.IsNullOrWhiteSpace(exePath) ? ResolveExePath() : exePath);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        return RunSchtasks(args, out error);
    }

    /// <summary>Deletes the auto-run task. Never throws; returns false with <paramref name="error"/>.</summary>
    public static bool RemoveTask(out string error) => RunSchtasks(BuildDeleteArgs(), out error);

    /// <summary>True when the "AIO-ST Autotest" scheduled task exists.</summary>
    public static bool IsTaskPresent()
    {
        try { return RunSchtasks(BuildQueryArgs(), out _); }
        catch { return false; }
    }

    /// <summary>Reads the scheduled start time from the task XML; false when the task is absent or unreadable.</summary>
    public static bool TryGetTaskTime(out string time, out string error)
    {
        time = string.Empty;
        error = string.Empty;
        if (!TryRunSchtasks(BuildXmlQueryArgs(), out string xml, out error)) return false;
        string? parsed = ParseStartTimeFromXml(xml);
        if (parsed is null)
        {
            error = "Start time not found in task XML.";
            return false;
        }
        time = parsed;
        return true;
    }

    private static bool RunSchtasks(string args, out string error)
    {
        error = string.Empty;
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = OemEncoding,
                    StandardErrorEncoding = OemEncoding
                }
            };
            if (!p.Start())
            {
                error = "Failed to start schtasks.exe.";
                return false;
            }
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(SchtasksTimeoutMs))
            {
                try { p.Kill(true); } catch { }
                error = "schtasks.exe timed out.";
                return false;
            }
            string outText = SafeResult(stdout);
            string errText = SafeResult(stderr);
            if (p.ExitCode != 0)
            {
                error = string.IsNullOrWhiteSpace(errText) ? outText.Trim() : errText.Trim();
                if (error.Length == 0) error = "schtasks.exe exited with code " + p.ExitCode + ".";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool TryRunSchtasks(string args, out string stdout, out string error)
    {
        stdout = string.Empty;
        error = string.Empty;
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = OemEncoding,
                    StandardErrorEncoding = OemEncoding
                }
            };
            if (!p.Start())
            {
                error = "Failed to start schtasks.exe.";
                return false;
            }
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(SchtasksTimeoutMs))
            {
                try { p.Kill(true); } catch { }
                error = "schtasks.exe timed out.";
                return false;
            }
            stdout = SafeResult(outTask);
            string errText = SafeResult(errTask);
            if (p.ExitCode != 0)
            {
                error = string.IsNullOrWhiteSpace(errText) ? stdout.Trim() : errText.Trim();
                if (error.Length == 0) error = "schtasks.exe exited with code " + p.ExitCode + ".";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static Encoding? ResolveOemEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(866); // OEM code page on Russian Windows; ASCII-safe elsewhere
        }
        catch { return null; }
    }

    private static string SafeResult(Task<string> task)
    {
        try { return task.Wait(2000) ? task.Result ?? string.Empty : string.Empty; }
        catch { return string.Empty; }
    }

    // ------------------------------------------------------------------ misc helpers

    /// <summary>Configured report folder (empty = default log folder next to the exe).</summary>
    public static string ResolveReportDir(string? configured, string logDir) =>
        string.IsNullOrWhiteSpace(configured) ? logDir : configured.Trim();

    /// <summary>Appends a timestamped line to the auto-run log. Never throws.</summary>
    public static void AppendLog(string logPath, string? line)
    {
        if (string.IsNullOrWhiteSpace(logPath) || string.IsNullOrWhiteSpace(line)) return;
        try
        {
            string? dir = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string stamped = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "] "
                             + line + Environment.NewLine;
            File.AppendAllText(logPath, stamped, Utf8NoBom);
        }
        catch { /* logging must never break the auto-run */ }
    }
}
