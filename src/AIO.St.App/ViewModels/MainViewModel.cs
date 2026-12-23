using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Services;
using AIO.St.Core.Services;
using AIO.St.Stress;

namespace AIO.St.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly IHardwareCollector _hardware;
    private readonly ISensorService _sensors;
    private readonly ISmartService _smart;
    private readonly IEventLogService _events;
    private readonly IReportService _report;
    private readonly ILocalizer _localizer;
    private readonly StressTestRunner _runner;

    private readonly Dictionary<string, object> _views = new();

    [ObservableProperty] private string _currentPage = "Dashboard";
    [ObservableProperty] private object? _currentContent;

    public MainViewModel(
        IHardwareCollector hardware,
        ISensorService sensors,
        ISmartService smart,
        IEventLogService events,
        IReportService report,
        ILocalizer localizer,
        StressTestRunner runner)
    {
        _hardware = hardware;
        _sensors = sensors;
        _smart = smart;
        _events = events;
        _report = report;
        _localizer = localizer;
        _runner = runner;

        Navigate("Dashboard");
    }

    private readonly HashSet<ReportViewModel> _reportHooked = new();

    private bool Attach(ReportViewModel rvm)
    {
        if (_reportHooked.Add(rvm))
            rvm.StressTestRequested += OnStressTestRequested;
        return true;
    }

    /// <summary>Verdict button: open the Stress tab and start the default stress test.</summary>
    private void OnStressTestRequested()
    {
        Navigate("Stress");
        if (CurrentContent is StressViewModel svm)
        {
            try
            {
                if (svm.StartCommand.CanExecute(null)) svm.StartCommand.Execute(null);
            }
            catch { /* stress start errors are reported by the Stress page itself */ }
        }
    }

    [RelayCommand]
    private void Navigate(string? page)
    {
        if (string.IsNullOrEmpty(page)) return;
        CurrentPage = page;

        if (!_views.TryGetValue(page, out var vm))
        {
            vm = page switch
            {
                "Dashboard" => new DashboardViewModel(_hardware, _smart, _events, _sensors),
                "Stress" => new StressViewModel(_runner, _sensors),
                "Benchmark" => new BenchmarkViewModel(),
                "Monitoring" => new MonitoringViewModel(_sensors),
                "Report" => new ReportViewModel(_hardware, _smart, _events, _report, _sensors),
                "Widget" => new WidgetSettingsViewModel(_localizer),
                "Settings" => new SettingsViewModel(_localizer),
                _ => _views["Dashboard"]
            };
            _views[page] = vm;
        }

        if (vm is ReportViewModel rvm) Attach(rvm);

        CurrentContent = vm;

        // Dashboard reads AppState (stress / benchmark results) — refresh the verdict on every visit.
        // After the first load this is a cheap re-evaluation (no WMI reload, no "Загрузка..." flicker).
        if (vm is DashboardViewModel dash)
        {
            try { _ = dash.RefreshOnVisitAsync(); } catch { }
        }
    }
}
