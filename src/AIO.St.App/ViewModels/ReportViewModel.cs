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

namespace AIO.St.App.ViewModels;

public partial class ReportViewModel : ObservableObject
{
    private readonly IHardwareCollector _hardware;
    private readonly ISmartService _smart;
    private readonly IEventLogService _events;
    private readonly IReportService _report;

    public ObservableCollection<string> VerdictLines { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildAiReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(BuildPdfCommand))]
    private bool _isBuilding;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    private bool _hasReport;

    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private string _reportPath = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenFolderCommand))]
    private string _aiReportPath = string.Empty;

    public ReportViewModel(IHardwareCollector hardware, ISmartService smart, IEventLogService events, IReportService report)
    {
        _hardware = hardware;
        _smart = smart;
        _events = events;
        _report = report;
    }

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

        var verdict = BuildVerdict(smart, ev);

        return new ReportData
        {
            Generated = DateTime.Now,
            Hardware = hw,
            Smart = smart,
            Events = ev,
            Stress = AppState.SnapshotStress().Cast<object>().ToList(),
            Benchmarks = AppState.SnapshotBenchmarks().Cast<object>().ToList(),
            Verdict = verdict
        };
    }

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
            var path = Path.Combine(Path.GetTempPath(), "aio-st-report.html");
            await Task.Run(() => File.WriteAllText(path, html, new UTF8Encoding(false)));

            VerdictLines.Clear();
            foreach (var v in data.Verdict) VerdictLines.Add(v);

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

            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "AIO-ST");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"aio-st-report-{DateTime.Now:yyyyMMdd-HHmm}.pdf");

            await Task.Run(() => ReportPdfService.SavePdf(data, path));

            VerdictLines.Clear();
            foreach (var v in data.Verdict) VerdictLines.Add(v);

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

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private async Task BuildAiReportAsync()
    {
        if (IsBuilding) return;
        IsBuilding = true;
        Status = Loc.Instance["report_building"];

        try
        {
            var data = await Task.Run(() => CollectReportData());

            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "AIO-ST");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"aio-st-report-{DateTime.Now:yyyyMMdd-HHmm}.md");

            var builder = new AiReportBuilder();
            await Task.Run(() => builder.Save(data, path, json: false));

            VerdictLines.Clear();
            foreach (var v in data.Verdict) VerdictLines.Add(v);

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
