using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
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
    private WidgetWindow? _widget;

    public MainWindow()
    {
        InitializeComponent();

        IHardwareCollector hardware = new HardwareCollector();
        _sensors = new SensorService();
        try { _sensors.Open(); } catch { /* no sensors available — the app keeps working */ }
        WebDashboardHost.Attach(_sensors);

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

        // Native (Win32) tray context menu — same look as Windows 11 system menus.
        TrayIcon.TrayRightMouseDown += OnTrayRightMouseDown;

        // Restore the desktop widget state from the previous session (widget.json).
        AppSettings.LoadWidgetSettings();
        Loaded += OnMainWindowLoaded;

        Closed += OnClosed;
    }

    private void OnMainWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (AppSettings.WidgetEnabled && _widget is null)
        {
            try
            {
                _widget = new WidgetWindow(_sensors);
                _widget.Closed += (_, _) => _widget = null;
                _widget.Show();
            }
            catch { }
        }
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

    private void OnTrayOsdClick(object sender, RoutedEventArgs e) => ToggleOsd();

    private void ToggleOsd()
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

    private void ToggleWidget()
    {
        try
        {
            if (_widget is null)
            {
                _widget = new WidgetWindow(_sensors);
                _widget.Closed += (_, _) => _widget = null;
                _widget.Show();
                AppSettings.WidgetEnabled = true;
            }
            else if (_widget.IsVisible)
            {
                _widget.Hide();
                AppSettings.WidgetEnabled = false;
            }
            else
            {
                _widget.Show();
                AppSettings.WidgetEnabled = true;
            }
            AppSettings.SaveWidgetSettings();
        }
        catch { }
    }

    // ---------------------------------------------------------------- native tray menu & window theme

    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_NONOTIFY = 0x0080;
    private const uint MF_STRING = 0x0000;
    private const uint MF_CHECKED = 0x0008;
    private const uint MF_SEPARATOR = 0x0800;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try { ApplyWindowTheme(); } catch { }
    }

    /// <summary>Follow the Windows app theme: dark caption bar with the app palette when the system is dark.</summary>
    private void ApplyWindowTheme()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        bool dark;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var v = key?.GetValue("AppsUseLightTheme");
            dark = v is int i && i == 0;
        }
        catch { dark = false; }

        int mode = dark ? 1 : 0;
        int hr = DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+, Win11) */, ref mode, sizeof(int));
        if (hr != 0)
            DwmSetWindowAttribute(hwnd, 19 /* same attribute, old id for Win10 1903/1909 */, ref mode, sizeof(int));
        if (!dark) return;

        // Caption/text/border colors are Windows 11 only — on Windows 10 these calls fail and are ignored
        // (the dark caption still comes from DWMWA_USE_IMMERSIVE_DARK_MODE above).
        int caption = 0x001C1714;  // COLORREF 0x00BBGGRR = #14171C
        int text = 0x00ECE8E6;     // #E6E8EC
        int border = 0x003D312A;   // #2A313D
        DwmSetWindowAttribute(hwnd, 35 /* DWMWA_CAPTION_COLOR */, ref caption, sizeof(int));
        DwmSetWindowAttribute(hwnd, 36 /* DWMWA_TEXT_COLOR */, ref text, sizeof(int));
        DwmSetWindowAttribute(hwnd, 34 /* DWMWA_BORDER_COLOR */, ref border, sizeof(int));
    }

    private void OnTrayRightMouseDown(object sender, RoutedEventArgs e)
    {
        try { ShowNativeTrayMenu(); } catch { }
    }

    private void ShowNativeTrayMenu()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetCursorPos(out POINT pt)) return;

        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            AppendMenu(menu, MF_STRING, (UIntPtr)1, Loc.Instance["tray_open"]);
            AppendMenu(menu, MF_STRING, (UIntPtr)2, Loc.Instance["tray_hide"]);
            AppendMenu(menu, MF_STRING, (UIntPtr)3, "OSD");
            string widgetLabel = Loc.Instance["tray_widget"];
            if (string.IsNullOrWhiteSpace(widgetLabel) || widgetLabel == "tray_widget") widgetLabel = "Виджет";
            uint widgetFlags = MF_STRING | (AppSettings.WidgetEnabled ? MF_CHECKED : 0);
            AppendMenu(menu, widgetFlags, (UIntPtr)5, widgetLabel);
            AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenu(menu, MF_STRING, (UIntPtr)4, Loc.Instance["tray_exit"]);

            SetForegroundWindow(hwnd);
            uint cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY, pt.X, pt.Y, hwnd, IntPtr.Zero);
            PostMessage(hwnd, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);

            switch (cmd)
            {
                case 1: ShowFromTray(); break;
                case 2: try { Hide(); } catch { } break;
                case 3: ToggleOsd(); break;
                case 5: ToggleWidget(); break;
                case 4: try { Close(); } catch { } break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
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
        try { TrayIcon.TrayRightMouseDown -= OnTrayRightMouseDown; } catch { }
        try { _trayTimer.Stop(); } catch { }
        try { _trayTimer.Tick -= OnTrayTimerTick; } catch { }
        try { _alerts.Stop(); _alerts.Dispose(); } catch { }
        try { _osd?.Close(); _osd = null; } catch { }
        try { _widget?.Close(); _widget = null; } catch { }
        try { TrayIcon.Dispose(); } catch { }

        try
        {
            if (_viewModel.CurrentContent is MonitoringViewModel mon) mon.Stop();
        }
        catch { }

        try { _sensors.Dispose(); } catch { }
    }
}
