using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AIO.St.App.Services;
using AIO.St.App.Views;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;

namespace AIO.St.App;

public partial class App : Application
{
    /// <summary>Nightly auto-run: default duration of each stress stage (Cpu/Memory/Gpu/Disk), seconds.</summary>
    private const int AutoRunDefaultPerKindSeconds = 300;

    /// <summary>How long the final notification MessageBox stays on screen before it closes itself.</summary>
    private const int AutoRunNotifySeconds = 20;

    private const uint WmClose = 0x0010;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static string AutoRunLogPath => Path.Combine(AppPaths.LogDir, "autorun.log");

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try { _ = AppPaths.LogDir; } catch { /* log folder next to the exe; failure falls back to Documents */ }
        DispatcherUnhandledException += (_, args) =>
        {
            // Keep the UI alive on unexpected errors from hardware/WMI calls.
            MessageBox.Show(args.Exception.Message, "AIO-ST", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        // --autorun: night scheduled run — no splash, no main window, run tests, build reports, notify, exit.
        bool autoRun = e.Args.Any(a => string.Equals(a, "--autorun", StringComparison.OrdinalIgnoreCase));
        if (autoRun)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int exitCode = 1;
            try
            {
                exitCode = await RunAutoRunAsync(e.Args);
            }
            catch (Exception ex)
            {
                AutoRunLog("Fatal: " + ex);
                try
                {
                    ShowAutoClosingMessageBox("AIO-ST — автопрогон",
                        "Ночной авто-прогон завершился с ошибкой:\n" + ex.Message, AutoRunNotifySeconds);
                }
                catch { }
            }
            try { Shutdown(exitCode); } catch { }
            return;
        }

        // --tray: autostart mode — no splash, window starts hidden in the tray.
        bool tray = e.Args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        SplashWindow? splash = null;
        if (!tray)
        {
            // Splash screen while the main window is being constructed.
            splash = new SplashWindow();
            splash.Show();
            try { await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render); } catch { }

            // Minimum splash time: the star flies to the middle between the pulse (x=229) and
            // the line end (x=430) — 0.8025 of the path length, ~2.41 s of the 3 s flight.
            // After that the splash closes as soon as MainWindow is ready; if it is still
            // loading, the cyclic animation simply keeps flying.
            const int SplashMs = 2407;
            var swSplash = Stopwatch.StartNew();
            int remainSplash = SplashMs - (int)swSplash.ElapsedMilliseconds;
            if (remainSplash > 0) await Task.Delay(remainSplash);
        }

        MainWindow main;
        try
        {
            main = new MainWindow();
        }
        catch
        {
            splash?.Close();
            throw;
        }

        if (tray)
        {
            main.ShowInTaskbar = false;
            main.Show();
            main.Hide();
        }
        else
        {
            main.Show();
            splash?.Close();
        }
    }

    // ------------------------------------------------------------------ --autorun (night run)

    private static int GetAutoRunPerKindSeconds(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i] ?? string.Empty;
            string? raw = null;
            if (string.Equals(a, "--autorun-seconds", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                raw = args[i + 1];
            else if (a.StartsWith("--autorun-seconds=", StringComparison.OrdinalIgnoreCase))
                raw = a.Substring("--autorun-seconds=".Length);

            if (!string.IsNullOrWhiteSpace(raw) && int.TryParse(raw.Trim(), out int sec))
                return Math.Clamp(sec, 1, 3600);
        }
        return AutoRunDefaultPerKindSeconds;
    }

    private static void AutoRunLog(string? line)
    {
        try { AutoRunService.AppendLog(AutoRunLogPath, line); } catch { }
    }

    /// <summary>
    /// Night auto-run: Cpu -> Memory -> Gpu -> Disk (same order as "All at once" in the UI),
    /// then builds HTML + JSON (+ PDF when it succeeds) reports, writes log\autorun.log,
    /// shows an auto-closing notification and returns the process exit code.
    /// </summary>
    private static async Task<int> RunAutoRunAsync(string[] args)
    {
        DateTime started = DateTime.Now;
        int perKind = GetAutoRunPerKindSeconds(args);
        AutoRunLog($"Auto-run started {started:yyyy-MM-dd HH:mm:ss} (per kind {perKind}s)");

        var errors = new List<string>();
        var stressSummaries = new List<string>();
        var kinds = new[] { StressKind.Cpu, StressKind.Memory, StressKind.Gpu, StressKind.Disk };

        ISensorService sensors = new SensorService();
        try { sensors.Open(); }
        catch (Exception ex) { AutoRunLog("Sensor open failed: " + ex.Message); }

        ReportData? data = null;
        try
        {
            var runner = new StressTestRunner(sensors);
            foreach (var kind in kinds)
            {
                try
                {
                    AutoRunLog($"Stress {kind}: start, {perKind}s");
                    var config = new StressConfig
                    {
                        Kind = kind,
                        Duration = TimeSpan.FromSeconds(perKind),
                        MaxTemperatureC = 90,
                        MaxGpuTemperatureC = 0,
                        StopOnFirstError = false,
                        Mode = StressMode.Normal,
                        LoadType = StressLoadType.Steady,
                        ThreadMode = StressThreadMode.Auto
                    };
                    var progress = new Progress<StressSample>(_ => { });
                    var result = await runner.RunAsync(config, progress, CancellationToken.None);
                    if (result is null)
                    {
                        errors.Add($"{kind}: результат не получен");
                        AutoRunLog($"Stress {kind}: no result");
                        continue;
                    }

                    AppState.AddStress(result);
                    stressSummaries.Add($"{kind}: {result.Summary}");
                    AutoRunLog($"Stress {kind}: {result.Summary} | errors={result.Errors} tempMax={result.MaxTempC:0.#}C");
                    if (result.Errors > 0)
                        errors.Add($"{kind}: ошибок движка — {result.Errors} ({result.Summary})");
                }
                catch (Exception ex)
                {
                    errors.Add($"{kind}: {ex.Message}");
                    AutoRunLog($"Stress {kind}: failed — {ex}");
                }
            }

            // Collect the report on a worker thread; sensors stay open for the snapshot.
            data = await Task.Run(() => CollectAutoRunReport(sensors));
        }
        finally
        {
            try { sensors.Dispose(); } catch { }
        }

        var reportDir = AutoRunService.ResolveReportDir(AppSettings.ReportDir, AppPaths.LogDir);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
        string htmlPath = Path.Combine(reportDir, "aio-st-report.html");
        string jsonPath = Path.Combine(reportDir, $"aio-st-report-{stamp}.json");
        string pdfPath = Path.Combine(reportDir, $"aio-st-report-{stamp}.pdf");
        bool htmlOk = false, jsonOk = false, pdfOk = false;

        try
        {
            Directory.CreateDirectory(reportDir);
            var report = new ReportService();
            await Task.Run(() => report.SaveHtml(data, htmlPath));
            htmlOk = File.Exists(htmlPath) && new FileInfo(htmlPath).Length > 0;
            if (!htmlOk) errors.Add("HTML-отчёт не создан");
            AutoRunLog($"HTML: {(htmlOk ? htmlPath : "FAILED")}");

            await Task.Run(() => new AiReportBuilder().Save(data, jsonPath, json: true));
            jsonOk = File.Exists(jsonPath) && new FileInfo(jsonPath).Length > 0;
            if (!jsonOk) errors.Add("JSON-отчёт не создан");
            AutoRunLog($"JSON: {(jsonOk ? jsonPath : "FAILED")}");

            try
            {
                await Task.Run(() => ReportPdfService.SavePdf(data, pdfPath));
                pdfOk = File.Exists(pdfPath) && new FileInfo(pdfPath).Length > 0;
                AutoRunLog($"PDF: {(pdfOk ? pdfPath : "FAILED")}");
            }
            catch (Exception ex)
            {
                // PDF is optional for the night run — HTML/JSON are the primary artifacts.
                AutoRunLog("PDF failed: " + ex.Message);
            }
        }
        catch (Exception ex)
        {
            errors.Add("Отчёт: " + ex.Message);
            AutoRunLog("Report failed: " + ex);
        }

        double elapsedMin = (DateTime.Now - started).TotalMinutes;
        AutoRunLog($"Auto-run finished: {(errors.Count == 0 ? "OK" : $"errors={errors.Count}")}, {elapsedMin:0.0} min");

        var message = new StringBuilder();
        message.AppendLine($"Ночной авто-прогон завершён за {elapsedMin:0.0} мин.");
        message.AppendLine();
        message.AppendLine("Стресс-тесты: Cpu → Memory → Gpu → Disk по " + perKind + " с");
        foreach (var s in stressSummaries) message.AppendLine("• " + s);
        message.AppendLine();
        message.AppendLine("Отчёты:");
        message.AppendLine(htmlOk ? "• HTML: " + htmlPath : "• HTML: не создан");
        message.AppendLine(jsonOk ? "• JSON: " + jsonPath : "• JSON: не создан");
        if (pdfOk) message.AppendLine("• PDF: " + pdfPath);
        if (errors.Count > 0)
        {
            message.AppendLine();
            message.AppendLine("Ошибки (" + errors.Count + "):");
            foreach (var err in errors) message.AppendLine("• " + err);
        }
        message.AppendLine();
        message.AppendLine("Журнал: " + AutoRunLogPath);

        try { ShowAutoClosingMessageBox("AIO-ST — автопрогон", message.ToString(), AutoRunNotifySeconds); }
        catch (Exception ex) { AutoRunLog("Notification failed: " + ex.Message); }

        return errors.Count == 0 ? 0 : 2;
    }

    private static ReportData CollectAutoRunReport(ISensorService sensors)
    {
        var hw = new HardwareInfo();
        try { hw = new HardwareCollector().Collect() ?? hw; } catch { }

        var smart = new List<SmartInfo>();
        try { smart = new SmartService().Collect() ?? smart; } catch { }

        var ev = new EventSummary();
        try { ev = new EventLogService().Collect(7) ?? ev; } catch { }

        var sensorItems = new List<SensorItem>();
        try
        {
            sensors.Update();
            sensorItems = sensors.GetAll()?.ToList() ?? sensorItems;
        }
        catch { }

        var stress = AppState.SnapshotStress();
        var benchmarks = AppState.SnapshotBenchmarks();

        var details = new List<VerdictLine>();
        try
        {
            foreach (var item in new VerdictService().Evaluate(hw, smart, ev, stress, benchmarks, sensorItems))
            {
                details.Add(new VerdictLine
                {
                    Area = item.Area,
                    Status = item.Status.ToString(),
                    Title = item.Title,
                    Detail = item.Detail
                });
            }
        }
        catch { }

        return new ReportData
        {
            Generated = DateTime.Now,
            Hardware = hw,
            Smart = smart,
            Events = ev,
            Stress = stress.Cast<object>().ToList(),
            Benchmarks = benchmarks.Cast<object>().ToList(),
            Verdict = new List<string>(),
            VerdictDetails = details,
            Sensors = sensorItems
        };
    }

    /// <summary>
    /// Shows a MessageBox that closes itself after <paramref name="seconds"/> — the scheduled night
    /// run must never leave a modal dialog waiting for a human until morning.
    /// </summary>
    private static void ShowAutoClosingMessageBox(string caption, string text, int seconds)
    {
        using var timer = new Timer(_ =>
        {
            try
            {
                IntPtr hwnd = FindWindow(null, caption);
                if (hwnd != IntPtr.Zero) PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
        }, null, TimeSpan.FromSeconds(Math.Max(1, seconds)), Timeout.InfiniteTimeSpan);

        MessageBox.Show(text, caption, MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
