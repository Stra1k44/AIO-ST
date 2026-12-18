using AIO.St.App.Views;
using AIO.St.Core.Models;
using AIO.St.Core.Services;

namespace AIO.St.App.Services;

/// <summary>
/// Owns the single desktop widget window: creates it on demand with the shared sensor service,
/// shows/hides it and keeps <see cref="AppSettings.WidgetEnabled"/> + widget.json in sync.
/// </summary>
public static class WidgetHost
{
    private static ISensorService? _sensors;
    private static WidgetWindow? _window;

    /// <summary>Raised after the widget visibility changes (settings button text refresh).</summary>
    public static event Action? VisibilityChanged;

    /// <summary>Current widget window instance, if it has been created (may be hidden).</summary>
    public static WidgetWindow? Window => _window;

    /// <summary>True when the widget window exists and is visible.</summary>
    public static bool IsVisible
    {
        get
        {
            try { return _window?.IsVisible == true; } catch { return false; }
        }
    }

    /// <summary>Remembers the shared sensor service (called once by MainWindow).</summary>
    public static void Attach(ISensorService sensors) => _sensors = sensors;

    /// <summary>
    /// Refreshes the shared sensor service and returns a snapshot for the widget sensor picker
    /// (empty when sensors are unavailable). Never throws.
    /// </summary>
    public static IReadOnlyList<SensorItem> ReadSensors()
    {
        try
        {
            var sensors = _sensors;
            if (sensors is null) return Array.Empty<SensorItem>();
            sensors.Update();
            return sensors.GetAll();
        }
        catch { return Array.Empty<SensorItem>(); }
    }

    /// <summary>Opens the app main window on the Settings page (widget gear button).</summary>
    public static void OpenSettings()
    {
        try
        {
            var app = System.Windows.Application.Current;
            if (app is null) return;
            // Splash may still be Application.MainWindow after closing, so look up the real main window among open windows.
            MainWindow? main = app.MainWindow as MainWindow;
            if (main is null)
            {
                foreach (System.Windows.Window window in app.Windows)
                {
                    if (window is MainWindow candidate)
                    {
                        main = candidate;
                        break;
                    }
                }
            }
            if (main is not null)
            {
                main.ShowSettingsPage();
                return;
            }
            if (app.MainWindow is { } other)
            {
                if (!other.IsVisible) other.Show();
                other.Activate();
            }
        }
        catch { }
    }

    private static WidgetWindow? EnsureWindow()
    {
        if (_window is not null) return _window;
        if (_sensors is null) return null;
        _window = new WidgetWindow(_sensors);
        _window.Closed += (_, _) =>
        {
            _window = null;
            NotifyVisibility();
        };
        return _window;
    }

    /// <summary>Shows the widget (creating it if needed) and persists WidgetEnabled = true.</summary>
    public static void ShowWidget()
    {
        try
        {
            var window = EnsureWindow();
            if (window is null) return;
            if (!window.IsVisible) window.Show();
            AppSettings.WidgetEnabled = true;
            AppSettings.SaveWidgetSettings();
            NotifyVisibility();
        }
        catch { }
    }

    /// <summary>Hides the widget and persists WidgetEnabled = false (used by the ✕ button and settings toggle).</summary>
    public static void HideWidget()
    {
        try
        {
            AppSettings.WidgetEnabled = false;
            if (_window is not null && _window.IsVisible)
            {
                try { _window.Hide(); } catch { }
            }
            AppSettings.SaveWidgetSettings();
            NotifyVisibility();
        }
        catch { }
    }

    /// <summary>Shows a hidden widget or hides a visible one.</summary>
    public static void Toggle()
    {
        if (IsVisible) HideWidget();
        else ShowWidget();
    }

    /// <summary>Startup restore: shows the widget when WidgetEnabled is true (no persistence side effects).</summary>
    public static void ShowIfEnabled()
    {
        try
        {
            if (!AppSettings.WidgetEnabled) return;
            var window = EnsureWindow();
            if (window is null) return;
            if (!window.IsVisible) window.Show();
            NotifyVisibility();
        }
        catch { }
    }

    /// <summary>Closes the widget window (application shutdown); does not touch persisted settings.</summary>
    public static void Close()
    {
        try { _window?.Close(); } catch { }
        _window = null;
        NotifyVisibility();
    }

    private static void NotifyVisibility()
    {
        try { VisibilityChanged?.Invoke(); } catch { }
    }
}
