using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;

namespace AIO.St.App.ViewModels;

public partial class ReportViewModel : ObservableObject
{
    private readonly IHardwareCollector _hardware;
    private readonly ISmartService _smart;
    private readonly IEventLogService _events;
    private readonly IReportService _report;

    public ObservableCollection<string> VerdictLines { get; } = new();

    /// <summary>Raised when the user asks to run a stress test from the verdict (missing stress data).</summary>
    public event Action? StressTestRequested;

    [ObservableProperty] private bool _showStressButton;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildAiReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildPdfCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildCertificateCommand))]
    private bool _isBuilding;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    private bool _hasReport;

    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private string _reportPath = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenFolderCommand))]
    private string _aiReportPath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasComparison))]
    private CompareResult? _comparison;

    /// <summary>True when a report comparison result is shown on the page.</summary>
    public bool HasComparison => Comparison is not null;

    public string CompareButtonText => LocOr("report_compare_btn", "Сравнить отчёты…");
    public string CertificateButtonText => LocOr("report_certificate_btn", "Сертификат PDF");
    public string CompareTitleText => LocOr("report_compare_title", "Сравнение отчётов");
    public string CompareColName => LocOr("report_compare_col_name", "Название");
    public string CompareColA => LocOr("report_compare_col_a", "A");
    public string CompareColB => LocOr("report_compare_col_b", "B");
    public string CompareColDelta => LocOr("report_compare_col_delta", "Δ");

    private readonly ISensorService? _sensors;

    public ReportViewModel(IHardwareCollector hardware, ISmartService smart, IEventLogService events, IReportService report, ISensorService? sensors = null)
    {
        _hardware = hardware;
        _smart = smart;
        _events = events;
        _report = report;
        _sensors = sensors;
    }

    private static string ReportDir => string.IsNullOrWhiteSpace(AppSettings.ReportDir) ? AppPaths.LogDir : AppSettings.ReportDir;

    private bool CanBuild() => !IsBuilding;
    private bool CanOpen() => HasReport && !string.IsNullOrEmpty(ReportPath) && File.Exists(ReportPath);
    private bool CanOpenFolder() => !string.IsNullOrEmpty(AiReportPath) && File.Exists(AiReportPath);

    private ReportData CollectReportData()
    {
        var hw = new HardwareInfo();
        try { hw = _hardware.Collect() ?? hw; } catch { }

        var smart = new List<SmartInfo>();
        try { smart = _smart.Collect() ?? smart; } catch { }

        var ev = new EventSummary();
        try { ev = _events.Collect(7) ?? ev; } catch { }

        var sensors = new List<SensorItem>();
        try
        {
            if (_sensors is not null)
            {
                _sensors.Update();
                sensors = _sensors.GetAll()?.ToList() ?? sensors;
            }
        }
        catch { }

        var stress = AppState.SnapshotStress();
        var benchmarks = AppState.SnapshotBenchmarks();

        var details = new List<VerdictLine>();
        try
        {
            var items = new VerdictService().Evaluate(hw, smart, ev, stress, benchmarks, sensors);
            foreach (var i in items)
                details.Add(new VerdictLine { Area = i.Area, Status = i.Status.ToString(), Title = i.Title, Detail = i.Detail });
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
            Verdict = BuildVerdict(smart, ev),
            VerdictDetails = details,
            Sensors = sensors
        };
    }

    private void FillVerdictLines(ReportData data)
    {
        VerdictLines.Clear();
        if (data.VerdictDetails is { Count: > 0 })
        {
            foreach (var v in data.VerdictDetails)
                VerdictLines.Add(string.IsNullOrWhiteSpace(v.Detail) ? $"{v.Area}: {v.Title}" : $"{v.Area}: {v.Title} — {v.Detail}");

            // No stress-test data in the verdict yet -> offer to run a test right away.
            ShowStressButton = data.VerdictDetails.Any(v =>
                v.Area == VerdictService.AreaStress && v.Status == VerdictStatus.Unknown.ToString());
        }
        else
        {
            ShowStressButton = false;
            foreach (var v in data.Verdict) VerdictLines.Add(v);
        }
    }

    [RelayCommand]
    private void GoToStressTest() => StressTestRequested?.Invoke();

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private async Task BuildAsync()
    {
        if (IsBuilding) return;
        IsBuilding = true;
        Status = Loc.Instance["report_building"];

        try
        {
            var data = await Task.Run(() => CollectReportData());

            var html = _report.BuildHtml(data);
            var dir = ReportDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "aio-st-report.html");
            await Task.Run(() => File.WriteAllText(path, html, new UTF8Encoding(false)));

            FillVerdictLines(data);

            ReportPath = path;
            HasReport = true;
            Status = string.Format(Loc.Instance["report_saved"], path);
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["report_error"], ex.Message);
        }
        finally
        {
            IsBuilding = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private async Task BuildPdfAsync()
    {
        if (IsBuilding) return;
        IsBuilding = true;
        Status = Loc.Instance["report_building"];

        try
        {
            var data = await Task.Run(() => CollectReportData());

            var dir = ReportDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"aio-st-report-{DateTime.Now:yyyyMMdd-HHmm}.pdf");

            await Task.Run(() => ReportPdfService.SavePdf(data, path));

            FillVerdictLines(data);

            AiReportPath = path;
            Status = string.Format(Loc.Instance["report_saved"], path);
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["report_error"], ex.Message);
        }
        finally
        {
            IsBuilding = false;
        }
    }

    /// <summary>Кнопка «Сертификат PDF»: «Сертификат стабильности» с хэшем SHA-256 и QR-кодом.</summary>
    [RelayCommand(CanExecute = nameof(CanBuild))]
    private async Task BuildCertificateAsync()
    {
        if (IsBuilding) return;
        IsBuilding = true;
        Status = Loc.Instance["report_building"];

        try
        {
            var data = await Task.Run(() => CollectReportData());

            var dir = ReportDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"aio-st-certificate-{DateTime.Now:yyyyMMdd-HHmm}.pdf");

            await Task.Run(() => CertificateService.SaveCertificate(data, path));

            FillVerdictLines(data);

            AiReportPath = path;
            Status = string.Format(LocOr("report_certificate_saved", "Сертификат сохранён: {0}"), path);
        }
        catch (Exception ex)
        {
            Status = string.Format(LocOr("report_certificate_error", "Ошибка сертификата: {0}"), ex.Message);
        }
        finally
        {
            IsBuilding = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private async Task BuildAiReportAsync()
    {
        if (IsBuilding) return;
        IsBuilding = true;
        Status = Loc.Instance["report_building"];

        try
        {
            var data = await Task.Run(() => CollectReportData());

            var dir = ReportDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"aio-st-report-{DateTime.Now:yyyyMMdd-HHmm}.md");

            var builder = new AiReportBuilder();
            await Task.Run(() => builder.Save(data, path, json: false));

            FillVerdictLines(data);

            AiReportPath = path;
            Status = string.Format(Loc.Instance["report_ai_saved"], path);
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["report_ai_error"], ex.Message);
        }
        finally
        {
            IsBuilding = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private void OpenFolder()
    {
        try
        {
            if (string.IsNullOrEmpty(AiReportPath) || !File.Exists(AiReportPath)) return;
            Process.Start(new ProcessStartInfo("explorer.exe")
            {
                Arguments = "/select,\"" + AiReportPath + "\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["report_ai_error"], ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open()
    {
        try
        {
            if (!File.Exists(ReportPath)) return;
            Process.Start(new ProcessStartInfo(ReportPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["report_error"], ex.Message);
        }
    }

    private static string LocOr(string key, string fallback)
    {
        var value = Loc.Instance[key];
        return string.IsNullOrEmpty(value) || value == key ? fallback : value;
    }

    /// <summary>Кнопка «Сравнить отчёты…»: выбор двух JSON-отчётов и показ таблицы отличий на странице.</summary>
    [RelayCommand]
    private async Task CompareReportsAsync()
    {
        try
        {
            var dir = ReportDir;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = LocOr("report_compare_title", "Сравнение отчётов"),
                Filter = LocOr("report_compare_filter", "JSON-отчёты (*.json)|*.json|Все файлы (*.*)|*.*"),
                Multiselect = true,
                CheckFileExists = true,
                InitialDirectory = Directory.Exists(dir) ? dir : AppPaths.LogDir,
            };
            if (dlg.ShowDialog() != true) return;

            var files = dlg.FileNames ?? Array.Empty<string>();
            if (files.Length != 2)
            {
                Status = string.Format(
                    LocOr("report_compare_need_two", "Выберите ровно два JSON-файла отчёта (выбрано: {0})"),
                    files.Length);
                return;
            }

            var service = new ReportCompareService();
            var result = await Task.Run(() => service.Compare(files[0], files[1]));

            Comparison = result;
            Status = string.Format(
                LocOr("report_compare_done", "Сравнение: {0} ↔ {1} — отличий: {2}"),
                Path.GetFileName(files[0]), Path.GetFileName(files[1]), result.ChangedCount);
        }
        catch (Exception ex)
        {
            Comparison = null;
            Status = string.Format(LocOr("report_compare_error", "Ошибка сравнения: {0}"), ex.Message);
        }
    }

    private static List<string> BuildVerdict(List<SmartInfo> smart, EventSummary ev)
    {
        var verdict = new List<string>();
        var loc = Loc.Instance;

        if (smart.Count == 0)
        {
            verdict.Add(loc["verdict_smart_none"]);
        }
        else
        {
            bool allOk = true;
            foreach (var s in smart)
            {
                verdict.Add(string.Format(loc["verdict_disk"], s.Model, s.Health, s.Wear, s.PowerOnHours));
                var h = (s.Health ?? string.Empty).ToLowerInvariant();
                if (!(h.Contains("ok") || h.Contains("healthy") || h.Contains("хорош") || h.Contains("здоров")))
                    allOk = false;
            }
            verdict.Add(string.Format(loc["verdict_smart_ok"]) + (allOk ? "" : " (!)"));
        }

        if (ev.TotalErrors > 0)
            verdict.Add(string.Format(loc["verdict_events"], ev.TotalErrors, ev.TotalWarnings));
        else
            verdict.Add(loc["verdict_events_ok"]);

        return verdict;
    }
}
