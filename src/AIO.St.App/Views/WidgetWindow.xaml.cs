using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using AIO.St.Core.Services;

namespace AIO.St.App.Views;

/// <summary>
/// Configurable desktop widget: one row per selected sensor (any SensorService sensor id
/// "hw|name"), short name on the left and formatted value on the right. Size, row count,
/// background opacity (0..100), text color and sensor selection follow
/// <see cref="AppSettings.WidgetScale"/>/<see cref="AppSettings.WidgetOpacity"/>/
/// <see cref="AppSettings.WidgetTextColor"/>/<see cref="AppSettings.WidgetItems"/> and re-apply
/// live via <see cref="ApplySettings"/>. Legacy fixed metrics (cputemp/cpuload/...) are mapped
/// to real sensors on the first sensor refresh.
/// Two vector (Path) corner buttons open Settings (gear) or hide the widget (✕); dragging works
/// on the rest of the surface and the position is stored in WidgetX/WidgetY (widget.json).
/// Polls the shared <see cref="ISensorService"/> every 1.5 s (not disposed here).
/// </summary>
public partial class WidgetWindow : Window
{
    public const double BasePadding = 12;
    public const double LabelColumnWidth = 88;
    public const double ValueColumnWidth = 94;
    /// <summary>Content width: label column + value column + normal padding (corner buttons do not add width).</summary>
    public const double BaseWidth = LabelColumnWidth + ValueColumnWidth + BasePadding * 2;
    public const double BaseRowHeight = 37;
    /// <summary>Top strip above the first row where the gear / close buttons sit (right-aligned to the values).</summary>
    public const double TopStripHeight = 20;
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(1500);

    /// <summary>Last created widget instance (null before creation / after close).</summary>
    public static WidgetWindow? Instance { get; private set; }

    private sealed class MetricRow
    {
        public string SensorId = string.Empty;
        public Grid Root = null!;
        public TextBlock Label = null!;
        public TextBlock Value = null!;
    }

    private readonly ISensorService _sensors;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _saveTimer;
    private readonly List<MetricRow> _rows = new();
    private List<SensorItem> _lastSensors = new();
    private string _appliedItems = "\0";
    private string _appliedColor = string.Empty;
    private int _appliedAlpha = -1;
    private Brush _valueBrush = Brushes.White;
    private Brush _labelBrush = Brushes.White;
    private bool _busy;
    private bool _placed;

    public WidgetWindow(ISensorService sensors)
    {
        _sensors = sensors ?? throw new ArgumentNullException(nameof(sensors));
        InitializeComponent();
        Instance = this;

        ApplyLocalizedText();
        ApplySettings();

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = RefreshInterval
        };
        _timer.Tick += OnTick;

        // Debounce position saves: LocationChanged fires many times during a drag.
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _saveTimer.Tick += OnSaveTimerTick;

        AppSettings.WidgetSettingsChanged += OnWidgetSettingsChanged;
        Loc.Instance.PropertyChanged += OnLocaleChanged;
        Loaded += OnLoaded;
        IsVisibleChanged += OnIsVisibleChanged;
        LocationChanged += OnLocationChanged;
        Closed += OnClosed;
    }

    private void OnWidgetSettingsChanged()
    {
        try
        {
            if (Dispatcher.CheckAccess()) ApplySettings();
            else Dispatcher.BeginInvoke(new Action(ApplySettings));
        }
        catch { }
    }

    private void OnLocaleChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        ApplyLocalizedText();
        UpdateText();
    }

    private void ApplyLocalizedText()
    {
        try
        {
            SettingsButton.ToolTip = LocText("widget_btn_settings", "Настройки виджета", "Widget settings");
            HideButton.ToolTip = LocText("widget_btn_hide", "Скрыть виджет", "Hide widget");
        }
        catch { }
    }

    /// <summary>Localized string with a built-in fallback so the widget works before keys are added.</summary>
    private static string LocText(string key, string ru, string en)
    {
        var value = Loc.Instance[key];
        if (!string.IsNullOrEmpty(value) && value != key) return value;
        return string.Equals(Loc.Instance.Culture, "en", StringComparison.OrdinalIgnoreCase) ? en : ru;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_placed)
        {
            _placed = true;
            PlaceFromSettings();
        }
        if (!_timer.IsEnabled) _timer.Start();
        UpdateText();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        try
        {
            if (IsVisible)
            {
                if (!_timer.IsEnabled) _timer.Start();
                UpdateText();
            }
            else
            {
                _timer.Stop();
            }
        }
        catch { }
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try
        {
            DragMove();
        }
        catch { /* mouse already released */ }
        SavePosition();
    }

    private void OnSettingsButtonClick(object sender, RoutedEventArgs e) => WidgetHost.OpenSettings();

    private void OnHideButtonClick(object sender, RoutedEventArgs e)
    {
        try { WidgetHost.HideWidget(); } catch { }
    }

    private void OnLocationChanged(object? sender, EventArgs e)
    {
        if (!_placed) return; // initial placement — nothing to persist yet
        try
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }
        catch { }
    }

    private void OnSaveTimerTick(object? sender, EventArgs e)
    {
        try { _saveTimer.Stop(); } catch { }
        SavePosition();
    }

    /// <summary>Applies the saved position (clamped to the virtual screen) or the default bottom-right corner.</summary>
    private void PlaceFromSettings()
    {
        double left, top;
        var va = SystemParameters.WorkArea;

        if (AppSettings.WidgetX.HasValue && AppSettings.WidgetY.HasValue)
        {
            left = AppSettings.WidgetX.Value;
            top = AppSettings.WidgetY.Value;
        }
        else
        {
            left = va.Right - Width - 24;
            top = va.Bottom - Height - 24;
        }

        Left = left;
        Top = top;
        ClampToScreen();
    }

    /// <summary>Keeps the widget reachable even if a monitor was removed / resolution changed / size changed.</summary>
    private void ClampToScreen()
    {
        try
        {
            double minLeft = SystemParameters.VirtualScreenLeft;
            double minTop = SystemParameters.VirtualScreenTop;
            double maxLeft = minLeft + SystemParameters.VirtualScreenWidth - Width;
            double maxTop = minTop + SystemParameters.VirtualScreenHeight - Height;
            if (maxLeft < minLeft) maxLeft = minLeft;
            if (maxTop < minTop) maxTop = minTop;
            Left = Math.Clamp(Left, minLeft, maxLeft);
            Top = Math.Clamp(Top, minTop, maxTop);
        }
        catch { }
    }

    private void SavePosition()
    {
        try
        {
            AppSettings.WidgetX = Left;
            AppSettings.WidgetY = Top;
            AppSettings.SaveWidgetSettings();
        }
        catch { }
    }

    /// <summary>
    /// Re-reads <see cref="AppSettings.WidgetItems"/>/<see cref="AppSettings.WidgetScale"/>/
    /// <see cref="AppSettings.WidgetOpacity"/>/<see cref="AppSettings.WidgetTextColor"/> and rebuilds
    /// rows / resizes the window / updates the background alpha and text color. Called on creation,
    /// on settings edits and on change events.
    /// </summary>
    public void ApplySettings()
    {
        try
        {
            double scale = AppSettings.ClampWidgetScale(AppSettings.WidgetScale);
            int opacity = AppSettings.ClampWidgetOpacity(AppSettings.WidgetOpacity);
            string items = AppSettings.NormalizeWidgetItems(AppSettings.WidgetItems);
            string colorHex = AppSettings.NormalizeWidgetTextColor(AppSettings.WidgetTextColor);

            if (!string.Equals(colorHex, _appliedColor, StringComparison.Ordinal))
            {
                Color baseColor = ParseColor(colorHex);
                _valueBrush = Freeze(new SolidColorBrush(Color.FromRgb(baseColor.R, baseColor.G, baseColor.B)));
                byte labelAlpha = (byte)Math.Round(255 * 0.6);
                _labelBrush = Freeze(new SolidColorBrush(Color.FromArgb(labelAlpha, baseColor.R, baseColor.G, baseColor.B)));
                _appliedColor = colorHex;
            }

            if (!string.Equals(items, _appliedItems, StringComparison.Ordinal) || _rows.Count == 0)
            {
                var ids = string.IsNullOrEmpty(items)
                    ? new List<string>()
                    : items.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
                RebuildRows(ids, scale);
                _appliedItems = items;
            }

            int rowCount = Math.Max(1, _rows.Count);
            Width = BaseWidth * scale;
            Height = (BaseRowHeight * rowCount + TopStripHeight) * scale;

            RootBorder.Padding = new Thickness(BasePadding * scale, 0, BasePadding * scale, 0);
            RootBorder.CornerRadius = new CornerRadius(12 * scale);
            // Buttons float in the top strip above the first row; rows keep the full content width,
            // so the right edge of the widget aligns with the right edge of the values.
            RowsPanel.Margin = new Thickness(0, TopStripHeight * scale, 0, 0);

            double buttonSize = 15 * scale;
            foreach (var b in new[] { SettingsButton, HideButton })
            {
                b.Width = buttonSize;
                b.Height = buttonSize;
                b.Margin = new Thickness(2 * scale, 0, 0, 0);
            }
            ButtonPanel.Margin = new Thickness(0, 2 * scale, 0, 0);

            double rowHeight = Math.Max(1, (Height - 2.0 - TopStripHeight * scale) / rowCount);
            foreach (var row in _rows)
            {
                row.Root.Height = rowHeight;
                row.Root.ColumnDefinitions[0].Width = new GridLength(LabelColumnWidth * scale);
                row.Label.FontSize = 12.5 * scale;
                row.Value.FontSize = 18 * scale;
                row.Label.Foreground = _labelBrush;
                row.Value.Foreground = _valueBrush;
            }

            byte alpha = AppSettings.WidgetOpacityToAlpha(opacity);
            if (alpha != _appliedAlpha)
            {
                var bg = new SolidColorBrush(Color.FromArgb(alpha, 0x10, 0x14, 0x18));
                bg.Freeze();
                RootBorder.Background = bg;
                byte borderAlpha = (byte)Math.Round(0x55 * opacity / 100.0);
                var border = new SolidColorBrush(Color.FromArgb(borderAlpha, 0xFF, 0xFF, 0xFF));
                border.Freeze();
                RootBorder.BorderBrush = border;
                _appliedAlpha = alpha;
            }

            if (_placed) ClampToScreen();
            if (IsLoaded) UpdateText();
        }
        catch { }
    }

    private void RebuildRows(IReadOnlyList<string> ids, double scale)
    {
        RowsPanel.Children.Clear();
        _rows.Clear();
        if (ids.Count == 0)
        {
            // Nothing selected → a single placeholder row "—".
            _rows.Add(AddRow(string.Empty, scale));
            return;
        }
        foreach (var id in ids.Take(WidgetSensors.MaxItems))
            _rows.Add(AddRow(id, scale));
    }

    private MetricRow AddRow(string sensorId, double scale)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelColumnWidth * scale) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var sensor = WidgetSensors.FindReading(_lastSensors, sensorId);
        string tip = WidgetSensors.FullLabel(sensor, sensorId);

        var label = new TextBlock
        {
            Text = WidgetSensors.ShortLabel(sensor, sensorId),
            Foreground = _labelBrush,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5 * scale,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = string.IsNullOrEmpty(tip) ? null : tip,
            Visibility = string.IsNullOrEmpty(sensorId) ? Visibility.Collapsed : Visibility.Visible
        };
        var value = new TextBlock
        {
            Text = "—",
            Foreground = _valueBrush,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 18 * scale,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = string.IsNullOrEmpty(tip) ? null : tip
        };
        Grid.SetColumn(label, 0);
        Grid.SetColumn(value, 1);
        grid.Children.Add(label);
        grid.Children.Add(value);
        RowsPanel.Children.Add(grid);

        return new MetricRow { SensorId = sensorId, Root = grid, Label = label, Value = value };
    }

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Color ParseColor(string hex)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color c) return c;
        }
        catch { }
        return Colors.White;
    }

    private void OnTick(object? sender, EventArgs e) => UpdateText();

    private async void UpdateText()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            List<SensorItem> items = new();
            await Task.Run(() =>
            {
                try
                {
                    _sensors.Update();
                    items = _sensors.GetAll().ToList();
                }
                catch { /* no sensors — keep empty */ }
            });
            _lastSensors = items;

            // Legacy metric keys (widget.json from v1.0.0) / empty selection → real sensor ids (migrated and saved).
            if (items.Count > 0)
            {
                string stored = AppSettings.NormalizeWidgetItems(AppSettings.WidgetItems);
                string resolved = WidgetSensors.ResolveItems(stored, items);
                if (!string.IsNullOrEmpty(resolved) && !string.Equals(resolved, stored, StringComparison.Ordinal))
                {
                    AppSettings.WidgetItems = resolved;
                    try { AppSettings.SaveWidgetSettings(); } catch { }
                    ApplySettings();
                }
            }

            string ghz = LocText("widget_unit_ghz", "ГГц", "GHz");
            foreach (var row in _rows)
            {
                if (string.IsNullOrEmpty(row.SensorId)) continue;
                var sensor = WidgetSensors.FindReading(items, row.SensorId);
                string text = WidgetSensors.FormatValue(sensor, ghz);
                if (!string.Equals(row.Value.Text, text, StringComparison.Ordinal))
                    row.Value.Text = text;

                string labelText = WidgetSensors.ShortLabel(sensor, row.SensorId);
                if (!string.Equals(row.Label.Text, labelText, StringComparison.Ordinal))
                    row.Label.Text = labelText;

                string tip = WidgetSensors.FullLabel(sensor, row.SensorId);
                if (!string.Equals(row.Label.ToolTip as string, tip, StringComparison.Ordinal))
                {
                    row.Label.ToolTip = string.IsNullOrEmpty(tip) ? null : tip;
                    row.Value.ToolTip = string.IsNullOrEmpty(tip) ? null : tip;
                }
            }
        }
        catch { }
        finally { _busy = false; }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try { AppSettings.WidgetSettingsChanged -= OnWidgetSettingsChanged; } catch { }
        try { Loc.Instance.PropertyChanged -= OnLocaleChanged; } catch { }
        try { _timer.Stop(); } catch { }
        try { _timer.Tick -= OnTick; } catch { }
        try { _saveTimer.Stop(); } catch { }
        try { _saveTimer.Tick -= OnSaveTimerTick; } catch { }
        try { LocationChanged -= OnLocationChanged; } catch { }
        if (ReferenceEquals(Instance, this)) Instance = null;
    }
}
