using System;
using System.IO;
using System.Text;

namespace AIO.St.App.Services;

/// <summary>
/// Append-only stress test log at %USERPROFILE%\Documents\AIO-ST\logs\stress.log.
/// Never throws to the caller — logging failures must not break the test.
/// </summary>
public static class StressLog
{
    private static readonly object Sync = new();
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    public static string DirPath
    {
        get
        {
            try
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (string.IsNullOrWhiteSpace(docs))
                    docs = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(docs, "AIO-ST", "logs");
            }
            catch
            {
                return Path.Combine(Environment.CurrentDirectory, "logs");
            }
        }
    }

    public static string FilePath => Path.Combine(DirPath, "stress.log");

    public static bool Exists
    {
        get
        {
            try { return File.Exists(FilePath); }
            catch { return false; }
        }
    }

    public static void Append(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(DirPath);
                var stamped = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}{Environment.NewLine}";
                File.AppendAllText(FilePath, stamped, Utf8NoBom);
            }
        }
        catch
        {
            // Disk/permission issue — keep the UI usable.
        }
    }
}
