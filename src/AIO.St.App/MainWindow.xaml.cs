using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.App.ViewModels;
using AIO.St.App.Views;
using AIO.St.Core.Services;
using AIO.St.Stress;
using Hardcodet.Wpf.TaskbarNotification;

namespace AIO.St.App;

public partial class MainWindow : Window
{
    private readonly ISensorService _sensors;
    private readonly MainViewModel _viewModel;
    private readonly AlertsService _alerts;
    private readonly DispatcherTimer _trayTimer;
    private OsdWindow? _osd;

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

        // Temperature alerts (tray balloon + sound) and live tray tooltip.
        _alerts = new AlertsService(_sensors, ShowAlert);
        _alerts.Start();

        _trayTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1.5)
        };
        _trayTimer.Tick += OnTrayTimerTick;
        _trayTimer.Start();
        UpdateTrayTooltip();

        Closed += OnClosed;
    }

    private void OnTrayTimerTick(object? sender, EventArgs e) => UpdateTrayTooltip();

    private void UpdateTrayTooltip()
    {
        try
        {
            var cpu = _alerts.CpuTempC;
            var gpu = _alerts.GpuTempC;
            string text;
            if (cpu.HasValue && gpu.HasValue)
            {
                text = string.Format(
                    CultureInfo.CurrentCulture,
                    Loc.Instance["tray_tooltip_both"],
                    cpu.Value.ToString("0", CultureInfo.CurrentCulture),
                    gpu.Value.ToString("0", CultureInfo.CurrentCulture));
            }
            else if (cpu.HasValue)
            {
                text = string.Format(
                    CultureInfo.CurrentCulture,
                    Loc.Instance["tray_tooltip_cpu"],
                    cpu.Value.ToString("0", CultureInfo.CurrentCulture));
            }
            else if (gpu.HasValue)
            {
                text = string.Format(
                    CultureInfo.CurrentCulture,
                    Loc.Instance["tray_tooltip_gpu"],
                    gpu.Value.ToString("0", CultureInfo.CurrentCulture));
            }
            else
            {
                text = Loc.Instance["tray_tooltip_none"];
            }

            if (!string.Equals(TrayIcon.ToolTipText, text, StringComparison.Ordinal))
                TrayIcon.ToolTipText = text;
        }
        catch { /* tray may be gone during shutdown */ }
    }

    private void ShowAlert(string title, string message)
    {
        try { TrayIcon.ShowBalloonTip(title, message, BalloonIcon.Warning); } catch { }
        try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
    }

    private void OnTrayLeftMouseDown(object sender, RoutedEventArgs e) => ShowFromTray();

    private void OnTrayOpenClick(object sender, RoutedEventArgs e) => ShowFromTray();

    private void OnTrayHideClick(object sender, RoutedEventArgs e)
    {
        try { Hide(); } catch { }
    }

    private void OnTrayOsdClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_osd is null)
            {
                _osd = new OsdWindow(_sensors);
                _osd.Closed += (_, _) => _osd = null;
                _osd.Show();
            }
            else if (_osd.IsVisible)
            {
                _osd.Hide();
            }
            else
            {
                _osd.Show();
            }
        }
        catch { }
    }

    private void OnTrayExitClick(object sender, RoutedEventArgs e)
    {
        try { Close(); } catch { }
    }

    private void ShowFromTray()
    {
        try
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = false;
            Focus();
        }
        catch { }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try { _trayTimer.Stop(); } catch { }
        try { _trayTimer.Tick -= OnTrayTimerTick; } catch { }
        try { _alerts.Stop(); _alerts.Dispose(); } catch { }
        try { _osd?.Close(); _osd = null; } catch { }
        try { TrayIcon.Dispose(); } catch { }

        try
        {
            if (_viewModel.CurrentContent is MonitoringViewModel mon) mon.Stop();
        }
        catch { }

        try { _sensors.Dispose(); } catch { }
    }
}
