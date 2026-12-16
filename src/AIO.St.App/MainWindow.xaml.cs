using System.Windows;
using AIO.St.App.Localization;
using AIO.St.App.ViewModels;
using AIO.St.Core.Services;
using AIO.St.Stress;

namespace AIO.St.App;

public partial class MainWindow : Window
{
    private readonly ISensorService _sensors;
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        IHardwareCollector hardware = new HardwareCollector();
        _sensors = new SensorService();
        try { _sensors.Open(); } catch { /* no sensors available — the app keeps working */ }

        ISmartService smart = new SmartService();
        IEventLogService events = new EventLogService();
        IReportService report = new ReportService();
        ILocalizer localizer = new JsonLocalizer();
        var runner = new StressTestRunner(_sensors);

        Loc.Instance.Init(localizer);

        _viewModel = new MainViewModel(hardware, _sensors, smart, events, report, localizer, runner);
        DataContext = _viewModel;

        Closed += OnClosed;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try
        {
            if (_viewModel.CurrentContent is MonitoringViewModel mon) mon.Stop();
        }
        catch { }

        try { _sensors.Dispose(); } catch { }
    }
}
