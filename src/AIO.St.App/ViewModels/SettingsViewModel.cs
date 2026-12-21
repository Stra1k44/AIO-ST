using System.Globalization;
using System.IO;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using QRCoder;

namespace AIO.St.App.ViewModels;

public partial class LanguageOption : ObservableObject
{
    public string Code { get; }
    [ObservableProperty] private string _title;
    public LanguageOption(string code, string title) { Code = code; _title = title; }
    public override string ToString() => Title;
}

public partial class PollIntervalOption : ObservableObject
{
    public int Value { get; }
    [ObservableProperty] private string _title;
    public PollIntervalOption(int value, string title) { Value = value; _title = title; }
    public override string ToString() => Title;
}

/// <summary>Widget size preset (scale factor: small 0.85, normal 1.0, large 1.25).</summary>
public partial class WidgetSizeOption : ObservableObject
{
    public double Scale { get; }
    [ObservableProperty] private string _title;
    public WidgetSizeOption(double scale, string title) { Scale = scale; _title = title; }
    public override string ToString() => Title;
}

/// <summary>Widget text color swatch (hex + preview brush).</summary>
public partial class WidgetColorOption : ObservableObject
{
    public string Hex { get; }
    public string Key { get; }
    public string RuFallback { get; }
    public string EnFallback { get; }
    public SolidColorBrush Brush { get; }
    [ObservableProperty] private string _title;

    public WidgetColorOption(string hex, string key, string ru, string en, string title)
    {
        Hex = hex;
        Key = key;
        RuFallback = ru;
        EnFallback = en;
        _title = title;
        var brush = new SolidColorBrush(ParseColor(hex));
        brush.Freeze();
        Brush = brush;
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

    public override string ToString() => Title;
}

/// <summary>One sensor entry in the widget sensor picker (combo item or selected chip).</summary>
public partial class WidgetSensorOption : ObservableObject
{
    public string Id { get; }
    /// <summary>Full label like the monitoring table: "Hardware · Name (unit)".</summary>
    public string Label { get; }
    /// <summary>Short name shown on the selected-sensor chip (and in the combo).</summary>
    public string ShortLabel { get; }

    public WidgetSensorOption(string id, string label, string? shortLabel = null)
    {
        Id = id;
        Label = label;
        ShortLabel = string.IsNullOrWhiteSpace(shortLabel) ? label : shortLabel!;
    }

    public override string ToString() => Label;
}

/// <summary>One slot in the widget sensor list (a ComboBox + ✕); may stay empty until a sensor is picked.</summary>
public partial class WidgetSensorSlot : ObservableObject
{
    [ObservableProperty] private WidgetSensorOption? _selectedSensor;

    /// <summary>Raised after the slot selection changed (the view model persists the widget selection).</summary>
    public event Action<WidgetSensorSlot>? SelectionChanged;

    partial void OnSelectedSensorChanged(WidgetSensorOption? value) => SelectionChanged?.Invoke(this);
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly ILocalizer _localizer;
    private bool _initialized;
    private bool _syncingLimitText;
    private bool _syncingWebDashToken;
    private bool _syncingWidget;

    public LanguageOption[] Languages { get; }
    public PollIntervalOption[] PollIntervals { get; }
    public WidgetSizeOption[] WidgetSizes { get; }

    public string PollLabel => Loc.Instance["settings_poll_label"];

    public string PollHint => Loc.Instance["settings_poll_hint"];

    public string ThemeText => Loc.Instance["settings_theme_line"];

    // Web dashboard strings: use localization keys when present, otherwise built-in fallback.
    public string WebDashUrlLabel => Tr("settings_webdash_url", "Адрес дашборда", "Dashboard address");
    public string WebDashCopyText => Tr("settings_webdash_copy", "Копировать адрес", "Copy address");
    public string WebDashCopiedText => Tr("settings_webdash_copied", "Адрес скопирован в буфер обмена", "Address copied to clipboard");
    public string WebDashTokenLabel => Tr("settings_webdash_token", "Ключ доступа", "Access key");
    public string WebDashTokenHint => Tr("settings_webdash_token_hint",
        "Пусто = без ключа (дашборд открыт всем в сети). С ключом адрес содержит ?key=… — открой его или отсканируй QR.",
        "Empty = no key (dashboard is open to everyone on the LAN). With a key the address includes ?key=… — open it or scan the QR.");
    public string WebDashNewKeyText => Tr("settings_webdash_new_key", "Новый ключ", "New key");
    public string WebDashInternetHint => Tr("settings_webdash_internet_hint",
        "Из интернета: пробросьте порт 8099 на роутере (или используйте VPN).",
        "From the internet: forward port 8099 on your router (or use a VPN).");
    public string WebDashAddressLabel => Tr("settings_webdash_address", "Адрес ПК в локальной сети", "PC address on the LAN");
    public string WebDashTroubleshootHint => Tr("settings_webdash_troubleshoot",
        "Если с телефона не открывается: проверьте брандмауэр Windows (входящий TCP 8099) и что телефон в той же Wi-Fi сети; на роутере отключите изоляцию клиентов.",
        "If the phone cannot open it: check Windows Firewall (inbound TCP 8099) and that the phone is on the same Wi-Fi network; disable client isolation on the router.");
    public string WebDashFirewallHint
    {
        get
        {
            if (!WebDashboardHost.IsAdministrator)
                return Tr("settings_webdash_firewall_user",
                    "Запуск без прав администратора: правило брандмауэра Windows для TCP 8099 не добавляется автоматически — запустите AIO-ST от администратора или разрешите входящий TCP 8099 вручную.",
                    "Not running as administrator: the Windows Firewall rule for TCP 8099 is not added automatically — start AIO-ST as administrator or allow inbound TCP 8099 manually.");
            if (WebDashboardHost.FirewallRuleAdded)
                return Tr("settings_webdash_firewall_admin",
                    "Брандмауэр Windows: входящее правило «AIO-ST Web Dashboard» для TCP 8099 добавлено автоматически.",
                    "Windows Firewall: the inbound rule \"AIO-ST Web Dashboard\" for TCP 8099 was added automatically.");
            return Tr("settings_webdash_firewall_failed",
                "Брандмауэр Windows: не удалось добавить правило для TCP 8099 — разрешите входящий TCP 8099 вручную.",
                "Windows Firewall: could not add the rule for TCP 8099 — allow inbound TCP 8099 manually.");
        }
    }

    /// <summary>All usable LAN addresses of this PC (virtual adapters filtered out), best first.</summary>
    public ObservableCollection<string> WebDashAddresses { get; } = new();

    [ObservableProperty] private string _selectedWebDashAddress = string.Empty;
    [ObservableProperty] private bool _webDashHasMultipleAddresses;

    [ObservableProperty] private LanguageOption? _selectedLanguage;
    [ObservableProperty] private int _selectedPollInterval;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private bool _alertsEnabled;
    [ObservableProperty] private string _cpuLimitText = string.Empty;
    [ObservableProperty] private string _gpuLimitText = string.Empty;
    [ObservableProperty] private bool _autoStart;
    [ObservableProperty] private string _reportDir = string.Empty;
    [ObservableProperty] private bool _webDashEnabled;
    [ObservableProperty] private string _webDashUrl = string.Empty;
    [ObservableProperty] private string _webDashToken = string.Empty;
    [ObservableProperty] private bool _webDashTokenEnabled;
    [ObservableProperty] private ImageSource? _webDashQrImage;

    // ---- Desktop widget card ----
    public ObservableCollection<WidgetColorOption> WidgetColors { get; } = new();
    /// <summary>Sensor slots shown in the widget card (1..12, may include empty slots), in display order.</summary>
    public ObservableCollection<WidgetSensorSlot> WidgetSensorSlots { get; } = new();
    /// <summary>All sensors offered by every slot ComboBox (stable catalog order).</summary>
    public ObservableCollection<WidgetSensorOption> AllWidgetSensors { get; } = new();

    [ObservableProperty] private string _widgetStatus = string.Empty;
    [ObservableProperty] private WidgetSizeOption? _selectedWidgetSize;
    [ObservableProperty] private WidgetColorOption? _selectedWidgetColor;
    [ObservableProperty] private double _widgetOpacity = AppSettings.DefaultWidgetOpacity;
    private bool _widgetSensorsLoading;

    public bool CanAddWidgetSensor => WidgetSensorSlots.Count < WidgetSensors.MaxItems;

    public string WidgetTitle => Tr("settings_widget_title", "Виджет", "Widget");
    public string WidgetMetricsLabel => Tr("settings_widget_metrics", "Показывать", "Show");
    public string WidgetSensorsLabel => Tr("settings_widget_sensors", "Датчики", "Sensors");
    public string WidgetAddSensorLabel => Tr("settings_widget_add_sensor", "Добавить датчик…", "Add sensor…");
    public string WidgetAddSensorButtonText => Tr("settings_widget_add_sensor_btn", "+ Датчик", "+ Sensor");
    public string WidgetChipRemoveText => Tr("settings_widget_sensor_chip_x", "✕", "✕");
    public string WidgetRemoveSensorTooltip => Tr("settings_widget_sensor_remove", "Убрать датчик", "Remove sensor");
    public string WidgetSizeLabel => Tr("settings_widget_size", "Размер", "Size");
    public string WidgetOpacityLabel => Tr("settings_widget_opacity", "Прозрачность фона, %", "Background opacity, %");
    public string WidgetColorLabel => Tr("settings_widget_color", "Цвет цифр", "Value color");
    public string WidgetSelectedCountText => string.Format(
        CultureInfo.CurrentCulture,
        Tr("settings_widget_selected", "Выбрано {0}/{1}", "Selected {0}/{1}"),
        WidgetSensorSlots.Count(s => s.SelectedSensor is not null),
        WidgetSensors.MaxItems);
    public string WidgetLimitTooltip => string.Format(CultureInfo.CurrentCulture, WidgetLimitText, WidgetSensors.MaxItems);
    public string WidgetToggleText => WidgetHost.IsVisible
        ? Tr("settings_widget_toggle_hide", "Скрыть виджет", "Hide widget")
        : Tr("settings_widget_toggle_show", "Показать виджет", "Show widget");
    public string WidgetHint => Tr("settings_widget_hint_v2",
        "Датчики, размер, прозрачность и цвет применяются к виджету сразу, без перезапуска.",
        "Sensors, size, opacity and color apply to the widget immediately, without restart.");

    private string WidgetLimitText => Tr("settings_widget_limit",
        "Можно выбрать не более {0} датчиков", "You can select at most {0} sensors");
    private string WidgetMinOneText => Tr("settings_widget_min_one",
        "На виджете должен остаться хотя бы один датчик", "At least one sensor must stay on the widget");

    public SettingsViewModel(ILocalizer localizer)
    {
        _localizer = localizer;
        Languages = new[]
        {
            new LanguageOption("ru", Loc.Instance["settings_lang_ru"]),
            new LanguageOption("en", Loc.Instance["settings_lang_en"])
        };
        PollIntervals = new[]
        {
            new PollIntervalOption(500, Loc.Instance["poll_500"]),
            new PollIntervalOption(1000, Loc.Instance["poll_1000"]),
            new PollIntervalOption(2000, Loc.Instance["poll_2000"])
        };
        var code = string.Equals(localizer.Culture, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ru";
        _selectedLanguage = Languages.FirstOrDefault(l => l.Code == code) ?? Languages[0];
        _selectedPollInterval = PollIntervals.Any(p => p.Value == AppSettings.PollIntervalMs) ? AppSettings.PollIntervalMs : 1000;
        _alertsEnabled = AppSettings.AlertsEnabled;
        _cpuLimitText = FormatLimit(AppSettings.CpuTempLimitC);
        _gpuLimitText = FormatLimit(AppSettings.GpuTempLimitC);
        _autoStart = AIO.St.App.Services.AutoStart.IsEnabled();
        _reportDir = string.IsNullOrWhiteSpace(AppSettings.ReportDir) ? AppPaths.LogDir : AppSettings.ReportDir;
        _webDashEnabled = AppSettings.WebDashEnabled;
        _syncingWebDashToken = true;
        try
        {
            _webDashToken = AppSettings.WebDashToken ?? string.Empty;
            _webDashTokenEnabled = !string.IsNullOrWhiteSpace(_webDashToken);
        }
        finally { _syncingWebDashToken = false; }
        RefreshWebDash();
        InitAutoRun();
        WidgetSizes = new[]
        {
            new WidgetSizeOption(0.85, Tr("settings_widget_size_small", "Маленький", "Small")),
            new WidgetSizeOption(1.0, Tr("settings_widget_size_normal", "Обычный", "Normal")),
            new WidgetSizeOption(1.25, Tr("settings_widget_size_large", "Крупный", "Large"))
        };
        InitWidgetColors();
        InitWidgetSettings();
        InitWidgetSlots();
        try { WidgetHost.VisibilityChanged += OnWidgetVisibilityChanged; } catch { }
        _initialized = true;
        _ = LoadWidgetSensorsAsync();
    }

    private void OnWidgetVisibilityChanged()
    {
        try { OnPropertyChanged(nameof(WidgetToggleText)); } catch { }
    }

    private void InitWidgetColors()
    {
        WidgetColors.Clear();
        WidgetColors.Add(CreateColor("#FFFFFF", "widget_color_white", "Белый", "White"));
        WidgetColors.Add(CreateColor("#8FD3FF", "widget_color_lightblue", "Голубой", "Light blue"));
        WidgetColors.Add(CreateColor("#9BE6A8", "widget_color_green", "Зелёный", "Green"));
        WidgetColors.Add(CreateColor("#FFD54F", "widget_color_yellow", "Жёлтый", "Yellow"));
        WidgetColors.Add(CreateColor("#FFA23D", "widget_color_orange", "Оранжевый", "Orange"));
        WidgetColors.Add(CreateColor("#FF6B6B", "widget_color_red", "Красный", "Red"));
        WidgetColors.Add(CreateColor("#FF8FD0", "widget_color_pink", "Розовый", "Pink"));
        WidgetColors.Add(CreateColor("#B39DFF", "widget_color_lavender", "Сиреневый", "Lavender"));
    }

    private static WidgetColorOption CreateColor(string hex, string key, string ru, string en) =>
        new(hex, key, ru, en, Tr(key, ru, en));

    /// <summary>Loads size/opacity/color of the widget from AppSettings into the card controls.</summary>
    private void InitWidgetSettings()
    {
        _syncingWidget = true;
        try
        {
            double scale = AppSettings.ClampWidgetScale(AppSettings.WidgetScale);
            SelectedWidgetSize = WidgetSizes.OrderBy(o => Math.Abs(o.Scale - scale)).First();
            WidgetOpacity = AppSettings.ClampWidgetOpacity(AppSettings.WidgetOpacity);
            string hex = AppSettings.NormalizeWidgetTextColor(AppSettings.WidgetTextColor);
            var color = WidgetColors.FirstOrDefault(c => string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase));
            if (color is null)
            {
                color = new WidgetColorOption(hex, string.Empty, hex, hex, hex);
                WidgetColors.Add(color);
            }
            SelectedWidgetColor = color;
        }
        finally { _syncingWidget = false; }
    }

    /// <summary>Builds the initial sensor slots from the stored selection (before the live sensor list arrives).</summary>
    private void InitWidgetSlots()
    {
        _syncingWidget = true;
        try
        {
            ClearWidgetSlots();
            foreach (var token in WidgetSensors.ParseTokens(AppSettings.WidgetItems).Take(WidgetSensors.MaxItems))
                WidgetSensorSlots.Add(NewWidgetSlot(OptionForToken(token)));
        }
        finally { _syncingWidget = false; }
        NotifyWidgetSelectionChanged();
    }

    private void ClearWidgetSlots()
    {
        foreach (var slot in WidgetSensorSlots) slot.SelectionChanged -= OnWidgetSlotSelectionChanged;
        WidgetSensorSlots.Clear();
    }

    /// <summary>Refreshes sensors and rebuilds the widget sensor slot list (async, never throws).</summary>
    private async Task LoadWidgetSensorsAsync()
    {
        if (_widgetSensorsLoading) return;
        _widgetSensorsLoading = true;
        try
        {
            var items = await Task.Run(() => WidgetHost.ReadSensors());
            if (items is null || items.Count == 0) return;
            ApplyWidgetSensors(items);
        }
        catch { }
        finally { _widgetSensorsLoading = false; }
    }

    /// <summary>
    /// Rebuilds the sensor catalog and slots from the fresh sensor list: migrates old metric keys,
    /// keeps current/empty slots where possible and refreshes the selectable sensors.
    /// </summary>
    private void ApplyWidgetSensors(IReadOnlyList<SensorItem> items)
    {
        string stored = AppSettings.NormalizeWidgetItems(AppSettings.WidgetItems);
        string resolved = WidgetSensors.ResolveItems(stored, items);
        bool migrated = !string.IsNullOrEmpty(resolved) && !string.Equals(resolved, stored, StringComparison.Ordinal);
        if (migrated)
        {
            // Migrate old fixed metrics (cputemp/cpuload/...) or empty selection to real sensor ids.
            AppSettings.WidgetItems = resolved;
            try
            {
                AppSettings.SaveWidgetSettings();
                AppSettings.NotifyWidgetSettingsChanged();
            }
            catch { }
        }

        var catalog = WidgetSensors.BuildCatalog(items);
        var tokens = WidgetSensors.ParseTokens(AppSettings.WidgetItems);

        _syncingWidget = true;
        try
        {
            AllWidgetSensors.Clear();
            foreach (var entry in catalog)
                AllWidgetSensors.Add(new WidgetSensorOption(entry.Id, entry.Label, entry.ShortLabel));
            foreach (var token in tokens)
            {
                if (AllWidgetSensors.Any(o => string.Equals(o.Id, token, StringComparison.OrdinalIgnoreCase))) continue;
                AllWidgetSensors.Add(new WidgetSensorOption(token, WidgetSensors.FullLabel(null, token),
                    WidgetSensors.ShortLabel(null, token)));
            }

            var currentIds = WidgetSensorSlots
                .Where(s => s.SelectedSensor is not null)
                .Select(s => s.SelectedSensor!.Id)
                .ToList();
            if (WidgetSensorSlots.Count == 0 || migrated || !currentIds.SequenceEqual(tokens, StringComparer.OrdinalIgnoreCase))
            {
                ClearWidgetSlots();
                foreach (var token in tokens.Take(WidgetSensors.MaxItems))
                    WidgetSensorSlots.Add(NewWidgetSlot(OptionForToken(token)));
            }
            else
            {
                // Keep current slots (including empty ones); point selections to the refreshed option instances.
                foreach (var slot in WidgetSensorSlots)
                {
                    var selected = slot.SelectedSensor;
                    if (selected is null) continue;
                    var option = OptionForToken(selected.Id);
                    if (!ReferenceEquals(slot.SelectedSensor, option)) slot.SelectedSensor = option;
                }
            }
        }
        finally { _syncingWidget = false; }
        NotifyWidgetSelectionChanged();
    }

    private WidgetSensorOption OptionForToken(string token)
    {
        var existing = AllWidgetSensors.FirstOrDefault(o => string.Equals(o.Id, token, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        string label = WidgetSensors.IsLegacyToken(token)
            ? WidgetSensors.ShortLabel(null, token)
            : WidgetSensors.FullLabel(null, token);
        if (string.IsNullOrWhiteSpace(label)) label = token;
        return new WidgetSensorOption(token, label, WidgetSensors.ShortLabel(null, token));
    }

    private WidgetSensorSlot NewWidgetSlot(WidgetSensorOption? option)
    {
        var slot = new WidgetSensorSlot { SelectedSensor = option };
        slot.SelectionChanged += OnWidgetSlotSelectionChanged;
        return slot;
    }

    private void OnWidgetSlotSelectionChanged(WidgetSensorSlot slot)
    {
        if (_syncingWidget) return;
        try
        {
            WidgetStatus = string.Empty;
            PersistSelectedWidgetSensors();
        }
        catch { }
    }

    private void NotifyWidgetSelectionChanged()
    {
        OnPropertyChanged(nameof(WidgetSelectedCountText));
        OnPropertyChanged(nameof(CanAddWidgetSensor));
        AddWidgetSensorCommand.NotifyCanExecuteChanged();
    }

    private bool CanAddWidgetSensorExecute() => WidgetSensorSlots.Count < WidgetSensors.MaxItems;

    [RelayCommand(CanExecute = nameof(CanAddWidgetSensorExecute))]
    private void AddWidgetSensor()
    {
        try
        {
            if (WidgetSensorSlots.Count >= WidgetSensors.MaxItems)
            {
                WidgetStatus = WidgetLimitTooltip;
                return;
            }
            WidgetStatus = string.Empty;
            _syncingWidget = true;
            try { WidgetSensorSlots.Add(NewWidgetSlot(null)); }
            finally { _syncingWidget = false; }
            NotifyWidgetSelectionChanged();
        }
        catch { }
    }

    [RelayCommand]
    private void RemoveWidgetSensor(WidgetSensorSlot? slot)
    {
        if (slot is null) return;
        try
        {
            if (WidgetSensorSlots.Count <= 1)
            {
                WidgetStatus = WidgetMinOneText;
                return;
            }
            int index = WidgetSensorSlots.IndexOf(slot);
            if (index < 0) return;
            bool hadSelection = slot.SelectedSensor is not null;
            _syncingWidget = true;
            try
            {
                slot.SelectionChanged -= OnWidgetSlotSelectionChanged;
                WidgetSensorSlots.RemoveAt(index);
            }
            finally { _syncingWidget = false; }

            WidgetStatus = string.Empty;
            if (hadSelection) PersistSelectedWidgetSensors();
            else NotifyWidgetSelectionChanged();
        }
        catch { }
    }

    private void PersistSelectedWidgetSensors()
    {
        AppSettings.WidgetItems = string.Join(",",
            WidgetSensorSlots
                .Where(s => s.SelectedSensor is not null)
                .Select(s => s.SelectedSensor!.Id)
                .Take(WidgetSensors.MaxItems));
        PersistWidgetSettings();
        NotifyWidgetSelectionChanged();
    }

    private void PersistWidgetSettings()
    {
        try
        {
            AppSettings.SaveWidgetSettings();
            AppSettings.NotifyWidgetSettingsChanged();
        }
        catch { }
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    partial void OnSelectedWidgetSizeChanged(WidgetSizeOption? value)
    {
        if (_syncingWidget || value is null) return;
        AppSettings.WidgetScale = AppSettings.ClampWidgetScale(value.Scale);
        PersistWidgetSettings();
    }

    partial void OnSelectedWidgetColorChanged(WidgetColorOption? value)
    {
        if (_syncingWidget || value is null) return;
        AppSettings.WidgetTextColor = AppSettings.NormalizeWidgetTextColor(value.Hex);
        PersistWidgetSettings();
    }

    partial void OnWidgetOpacityChanged(double value)
    {
        if (_syncingWidget) return;
        int opacity = AppSettings.ClampWidgetOpacity((int)Math.Round(value));
        AppSettings.WidgetOpacity = opacity;
        PersistWidgetSettings();
    }

    [RelayCommand]
    private void ToggleWidget()
    {
        try
        {
            WidgetHost.Toggle();
            OnPropertyChanged(nameof(WidgetToggleText));
            if (_initialized) Status = Loc.Instance["settings_saved"];
        }
        catch { }
    }

    private void RaiseWidgetTexts()
    {
        OnPropertyChanged(nameof(WidgetTitle));
        OnPropertyChanged(nameof(WidgetMetricsLabel));
        OnPropertyChanged(nameof(WidgetSensorsLabel));
        OnPropertyChanged(nameof(WidgetAddSensorLabel));
        OnPropertyChanged(nameof(WidgetAddSensorButtonText));
        OnPropertyChanged(nameof(WidgetChipRemoveText));
        OnPropertyChanged(nameof(WidgetRemoveSensorTooltip));
        OnPropertyChanged(nameof(WidgetSizeLabel));
        OnPropertyChanged(nameof(WidgetOpacityLabel));
        OnPropertyChanged(nameof(WidgetColorLabel));
        OnPropertyChanged(nameof(WidgetSelectedCountText));
        OnPropertyChanged(nameof(WidgetToggleText));
        OnPropertyChanged(nameof(WidgetHint));
        OnPropertyChanged(nameof(WidgetLimitTooltip));
    }

    partial void OnAutoStartChanged(bool value)
    {
        AIO.St.App.Services.AutoStart.Set(value);
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    partial void OnWebDashEnabledChanged(bool value)
    {
        WebDashboardHost.Apply(value);
        OnPropertyChanged(nameof(WebDashFirewallHint));
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    partial void OnWebDashTokenChanged(string value)
    {
        if (_syncingWebDashToken) return;
        var normalized = (value ?? string.Empty).Trim();
        if (!string.Equals(normalized, value, StringComparison.Ordinal))
        {
            _syncingWebDashToken = true;
            try { WebDashToken = normalized; } finally { _syncingWebDashToken = false; }
        }
        AppSettings.WebDashToken = normalized;
        WebDashboardHost.SetToken(normalized);
        _syncingWebDashToken = true;
        try { WebDashTokenEnabled = normalized.Length > 0; } finally { _syncingWebDashToken = false; }
        RefreshWebDash();
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    partial void OnWebDashTokenEnabledChanged(bool value)
    {
        if (_syncingWebDashToken) return;
        if (value)
        {
            if (string.IsNullOrWhiteSpace(WebDashToken)) WebDashToken = GenerateToken();
        }
        else if (!string.IsNullOrEmpty(WebDashToken))
        {
            WebDashToken = string.Empty;
        }
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    [RelayCommand]
    private void CopyWebDashUrl()
    {
        try
        {
            Clipboard.SetText(WebDashUrl);
            Status = WebDashCopiedText;
        }
        catch
        {
            try
            {
                Clipboard.SetDataObject(WebDashUrl, true);
                Status = WebDashCopiedText;
            }
            catch { Status = Loc.Instance["common_error"]; }
        }
    }

    [RelayCommand]
    private void NewWebDashToken()
    {
        _syncingWebDashToken = true;
        try { WebDashTokenEnabled = true; } finally { _syncingWebDashToken = false; }
        WebDashToken = GenerateToken();
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    private void RefreshWebDash()
    {
        // All usable LAN addresses (virtual adapters such as Kerio/Parsec/Hyper-V are filtered out).
        IReadOnlyList<string> ips;
        try { ips = WebDashboardHost.LocalIps; } catch { ips = Array.Empty<string>(); }

        if (!WebDashAddresses.SequenceEqual(ips))
        {
            WebDashAddresses.Clear();
            foreach (var ip in ips) WebDashAddresses.Add(ip);
        }
        WebDashHasMultipleAddresses = WebDashAddresses.Count > 1;

        // Keep the current selection while it is still valid; otherwise take the best address.
        if (string.IsNullOrWhiteSpace(SelectedWebDashAddress) || !WebDashAddresses.Contains(SelectedWebDashAddress))
        {
            var best = WebDashAddresses.FirstOrDefault() ?? string.Empty;
            if (!string.Equals(SelectedWebDashAddress, best, StringComparison.Ordinal))
                SelectedWebDashAddress = best;
        }

        UpdateWebDashUrl();
        OnPropertyChanged(nameof(WebDashFirewallHint));
    }

    partial void OnSelectedWebDashAddressChanged(string value)
    {
        if (!_initialized) return;
        UpdateWebDashUrl();
    }

    private void UpdateWebDashUrl()
    {
        var ip = string.IsNullOrWhiteSpace(SelectedWebDashAddress) ? WebDashboardHost.LocalIp : SelectedWebDashAddress;
        WebDashUrl = WebDashboardHost.BuildUrl(ip, WebDashboardHost.Port, WebDashToken);
        WebDashQrImage = BuildQr(WebDashUrl);
    }

    private static string GenerateToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    private static ImageSource? BuildQr(string text)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(data).GetGraphic(8);
            using var ms = new MemoryStream(png);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = ms;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    private static string Tr(string key, string ru, string en)
    {
        var value = Loc.Instance[key];
        if (!string.IsNullOrEmpty(value) && value != key) return value;
        return string.Equals(Loc.Instance.Culture, "en", StringComparison.OrdinalIgnoreCase) ? en : ru;
    }

    [RelayCommand]
    private void ChooseReportDir()
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = Loc.Instance["settings_report_dir"],
                InitialDirectory = Directory.Exists(ReportDir) ? ReportDir : AppPaths.LogDir
            };
            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            {
                AppSettings.ReportDir = dlg.FolderName;
                ReportDir = dlg.FolderName;
                if (_initialized) Status = Loc.Instance["settings_saved"];
            }
        }
        catch { }
    }

    private void RefreshOptionTitles()
    {
        foreach (var l in Languages) l.Title = Loc.Instance["settings_lang_" + l.Code];
        foreach (var p in PollIntervals) p.Title = Loc.Instance["poll_" + p.Value];
        foreach (var w in WidgetSizes)
        {
            w.Title = w.Scale switch
            {
                <= 0.9 => Tr("settings_widget_size_small", "Маленький", "Small"),
                >= 1.2 => Tr("settings_widget_size_large", "Крупный", "Large"),
                _ => Tr("settings_widget_size_normal", "Обычный", "Normal")
            };
        }
        foreach (var c in WidgetColors)
        {
            if (!string.IsNullOrEmpty(c.Key))
                c.Title = Tr(c.Key, c.RuFallback, c.EnFallback);
        }
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (value is null) return;
        try { _localizer.Culture = value.Code; } catch { }
        Loc.Instance.Culture = value.Code;
        RefreshOptionTitles();
        OnPropertyChanged(nameof(PollLabel));
        OnPropertyChanged(nameof(PollHint));
        OnPropertyChanged(nameof(ThemeText));
        OnPropertyChanged(nameof(WebDashUrlLabel));
        OnPropertyChanged(nameof(WebDashCopyText));
        OnPropertyChanged(nameof(WebDashCopiedText));
        OnPropertyChanged(nameof(WebDashTokenLabel));
        OnPropertyChanged(nameof(WebDashTokenHint));
        OnPropertyChanged(nameof(WebDashNewKeyText));
        OnPropertyChanged(nameof(WebDashInternetHint));
        OnPropertyChanged(nameof(WebDashAddressLabel));
        OnPropertyChanged(nameof(WebDashTroubleshootHint));
        OnPropertyChanged(nameof(WebDashFirewallHint));
        OnPropertyChanged(nameof(BackupTitle));
        OnPropertyChanged(nameof(BackupHint));
        OnPropertyChanged(nameof(BackupExportText));
        OnPropertyChanged(nameof(BackupImportText));
        OnPropertyChanged(nameof(BackupRestartHint));
        RaiseWidgetTexts();
        RaiseAutoRunTexts();
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    partial void OnSelectedPollIntervalChanged(int value)
    {
        if (value <= 0) value = 1000;
        AppSettings.PollIntervalMs = value;
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    partial void OnAlertsEnabledChanged(bool value)
    {
        AppSettings.AlertsEnabled = value;
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    partial void OnCpuLimitTextChanged(string value)
    {
        if (_syncingLimitText) return;
        if (TryParseLimit(value, out var limit))
        {
            AppSettings.CpuTempLimitC = limit;
            if (_initialized) Status = Loc.Instance["settings_saved"];
        }
        else
        {
            var reverted = FormatLimit(AppSettings.CpuTempLimitC);
            _syncingLimitText = true;
            try { CpuLimitText = reverted; } finally { _syncingLimitText = false; }
            if (_initialized) Status = Loc.Instance["alerts_invalid"];
        }
    }

    partial void OnGpuLimitTextChanged(string value)
    {
        if (_syncingLimitText) return;
        if (TryParseLimit(value, out var limit))
        {
            AppSettings.GpuTempLimitC = limit;
            if (_initialized) Status = Loc.Instance["settings_saved"];
        }
        else
        {
            var reverted = FormatLimit(AppSettings.GpuTempLimitC);
            _syncingLimitText = true;
            try { GpuLimitText = reverted; } finally { _syncingLimitText = false; }
            if (_initialized) Status = Loc.Instance["alerts_invalid"];
        }
    }

    private static string FormatLimit(double value) =>
        value.ToString("0.#", CultureInfo.CurrentCulture);

    private static bool TryParseLimit(string? text, out double limit)
    {
        limit = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var normalized = text.Trim().Replace(',', '.');
        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            return false;
        if (double.IsNaN(parsed) || double.IsInfinity(parsed)) return false;
        if (parsed < AlertsService.MinLimitC || parsed > AlertsService.MaxLimitC) return false;
        limit = parsed;
        return true;
    }

    // ---- Configuration backup (export / import) ----

    public string BackupTitle => Tr("settings_backup", "Резервная копия настроек", "Settings backup");
    public string BackupHint => Tr("settings_backup_hint",
        "Один JSON-файл: все настройки, профили стресса, слоты монитора и параметры веб-дашборда (включая ключ доступа).",
        "One JSON file: all settings, stress profiles, monitor slots and web dashboard options (including the access key).");
    public string BackupExportText => Tr("settings_backup_export", "Экспорт настроек…", "Export settings…");
    public string BackupImportText => Tr("settings_backup_import", "Импорт настроек…", "Import settings…");
    public string BackupRestartHint => Tr("settings_backup_restart_hint",
        "Профили стресса и слоты монитора подхватятся после перезапуска приложения.",
        "Stress profiles and monitor slots take effect after the app restarts.");

    private string BackupExportDialogTitle => Tr("settings_backup_export_dialog",
        "Сохранить резервную копию настроек", "Save settings backup");
    private string BackupImportDialogTitle => Tr("settings_backup_import_dialog",
        "Выберите файл резервной копии настроек", "Choose a settings backup file");
    private string BackupImportConfirm => Tr("settings_backup_import_confirm",
        "Импортировать настройки из выбранного файла? Текущие настройки, профили стресса и слоты монитора будут заменены.",
        "Import settings from the selected file? Current settings, stress profiles and monitor slots will be replaced.");
    private string BackupExportedFormat => Tr("settings_backup_exported",
        "Настройки экспортированы: {0}", "Settings exported: {0}");
    private string BackupImportedFormat => Tr("settings_backup_imported",
        "Настройки импортированы: профилей — {0}, слотов монитора — {1}",
        "Settings imported: profiles — {0}, monitor slots — {1}");
    private string BackupErrorFormat => Tr("settings_backup_error",
        "Ошибка резервной копии: {0}", "Backup error: {0}");

    [RelayCommand]
    private void ExportSettings()
    {
        try
        {
            if (ConfigBackup.ExportWithDialog(BackupExportDialogTitle, out var savedPath, out var error))
                Status = string.Format(CultureInfo.CurrentCulture, BackupExportedFormat, Path.GetFileName(savedPath));
            else if (!string.IsNullOrEmpty(error))
                Status = string.Format(CultureInfo.CurrentCulture, BackupErrorFormat, error);
        }
        catch (Exception ex)
        {
            Status = string.Format(CultureInfo.CurrentCulture, BackupErrorFormat, ex.Message);
        }
    }

    [RelayCommand]
    private void ImportSettings()
    {
        try
        {
            var result = ConfigBackup.ImportWithDialog(BackupImportDialogTitle, BackupImportConfirm, "AIO-ST");
            if (result.Cancelled) return;
            if (!result.Success)
            {
                Status = string.Format(CultureInfo.CurrentCulture, BackupErrorFormat, result.Error);
                return;
            }

            SyncFromImportedSettings();
            Status = string.Format(CultureInfo.CurrentCulture, BackupImportedFormat,
                result.ProfilesCount, result.MonitorSlotsCount);
        }
        catch (Exception ex)
        {
            Status = string.Format(CultureInfo.CurrentCulture, BackupErrorFormat, ex.Message);
        }
    }

    /// <summary>Refreshes every bound control after AppSettings were replaced by an imported backup.</summary>
    private void SyncFromImportedSettings()
    {
        var wasInitialized = _initialized;
        _initialized = false;
        try
        {
            var code = string.Equals(Loc.Instance.Culture, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ru";
            var lang = Languages.FirstOrDefault(l => l.Code == code);
            if (lang is not null && !ReferenceEquals(SelectedLanguage, lang))
                SelectedLanguage = lang;

            if (PollIntervals.Any(p => p.Value == AppSettings.PollIntervalMs))
                SelectedPollInterval = AppSettings.PollIntervalMs;

            AlertsEnabled = AppSettings.AlertsEnabled;

            _syncingLimitText = true;
            try
            {
                CpuLimitText = FormatLimit(AppSettings.CpuTempLimitC);
                GpuLimitText = FormatLimit(AppSettings.GpuTempLimitC);
            }
            finally { _syncingLimitText = false; }

            ReportDir = string.IsNullOrWhiteSpace(AppSettings.ReportDir) ? AppPaths.LogDir : AppSettings.ReportDir;

            WebDashEnabled = AppSettings.WebDashEnabled;

            _syncingWebDashToken = true;
            try
            {
                WebDashToken = AppSettings.WebDashToken ?? string.Empty;
                WebDashTokenEnabled = !string.IsNullOrWhiteSpace(WebDashToken);
            }
            finally { _syncingWebDashToken = false; }
            RefreshWebDash();
            InitWidgetSettings();
            InitWidgetSlots();
            _ = LoadWidgetSensorsAsync();

            RaiseLocalizedTexts();
        }
        finally { _initialized = wasInitialized; }
    }

    /// <summary>Re-reads every localized string shown in Settings (used when language changed outside the combo).</summary>
    private void RaiseLocalizedTexts()
    {
        RefreshOptionTitles();
        OnPropertyChanged(nameof(PollLabel));
        OnPropertyChanged(nameof(PollHint));
        OnPropertyChanged(nameof(ThemeText));
        OnPropertyChanged(nameof(WebDashUrlLabel));
        OnPropertyChanged(nameof(WebDashCopyText));
        OnPropertyChanged(nameof(WebDashCopiedText));
        OnPropertyChanged(nameof(WebDashTokenLabel));
        OnPropertyChanged(nameof(WebDashTokenHint));
        OnPropertyChanged(nameof(WebDashNewKeyText));
        OnPropertyChanged(nameof(WebDashInternetHint));
        OnPropertyChanged(nameof(WebDashAddressLabel));
        OnPropertyChanged(nameof(WebDashTroubleshootHint));
        OnPropertyChanged(nameof(WebDashFirewallHint));
        OnPropertyChanged(nameof(BackupTitle));
        OnPropertyChanged(nameof(BackupHint));
        OnPropertyChanged(nameof(BackupExportText));
        OnPropertyChanged(nameof(BackupImportText));
        OnPropertyChanged(nameof(BackupRestartHint));
        RaiseAutoRunTexts();
    }

    // ---- Scheduled night auto-run (Windows Task Scheduler) ----

    public string AutoRunTitle => Tr("settings_autorun_title", "Авто-прогон по расписанию", "Scheduled auto-run");
    public string AutoRunEnableText => Tr("settings_autorun_enable", "Включить ночной авто-прогон", "Enable nightly auto-run");
    public string AutoRunTimeLabel => Tr("settings_autorun_time", "Время запуска (ЧЧ:ММ)", "Start time (HH:MM)");
    public string AutoRunApplyText => Tr("settings_autorun_apply", "Применить", "Apply");
    public string AutoRunHint => Tr("settings_autorun_hint",
        "Ежедневно в указанное время AIO-ST запустится без окна: стресс-тест CPU → ОЗУ → GPU → диск, затем HTML/JSON-отчёты и уведомление. Задача создаётся в Планировщике заданий Windows («AIO-ST Autotest»).",
        "Every day at the set time AIO-ST starts without a window: CPU → Memory → GPU → Disk stress, then HTML/JSON reports and a notification. Creates the Windows Task Scheduler task \"AIO-ST Autotest\".");
    public string AutoRunStateOnFormat => Tr("settings_autorun_state_on", "Задача создана — ежедневно в {0}", "Task created — daily at {0}");
    public string AutoRunStateOff => Tr("settings_autorun_state_off", "Задача не создана", "Task not created");
    public string AutoRunInvalidTime => Tr("settings_autorun_invalid_time", "Укажите время в формате ЧЧ:ММ (00:00–23:59)", "Enter the time as HH:MM (00:00–23:59)");
    public string AutoRunCreatedFormat => Tr("settings_autorun_created", "Задача создана: ежедневно в {0}", "Task created: daily at {0}");
    public string AutoRunRemoved => Tr("settings_autorun_removed", "Задача удалена", "Task removed");
    public string AutoRunAbsent => Tr("settings_autorun_absent", "Задача не создана", "No scheduled task");
    public string AutoRunErrorFormat => Tr("settings_autorun_error", "Ошибка планировщика: {0}", "Scheduler error: {0}");

    [ObservableProperty] private bool _autoRunEnabled;
    [ObservableProperty] private string _autoRunTime = AutoRunService.DefaultTime;
    [ObservableProperty] private string _autoRunState = string.Empty;

    /// <summary>Restores the scheduled task state (present + start time) when Settings loads.</summary>
    private void InitAutoRun()
    {
        bool present = false;
        try { present = AutoRunService.IsTaskPresent(); } catch { }
        string time = AutoRunService.DefaultTime;
        if (present)
        {
            try
            {
                if (AutoRunService.TryGetTaskTime(out var parsed, out _)) time = parsed;
            }
            catch { }
        }
        AutoRunEnabled = present;
        AutoRunTime = time;
        AutoRunState = present
            ? string.Format(CultureInfo.CurrentCulture, AutoRunStateOnFormat, time)
            : AutoRunStateOff;
    }

    [RelayCommand]
    private void ApplyAutoRun()
    {
        if (AutoRunEnabled)
        {
            if (!AutoRunService.TryParseTime(AutoRunTime, out var normalized))
            {
                Status = AutoRunInvalidTime;
                AutoRunState = AutoRunInvalidTime;
                return;
            }
            AutoRunTime = normalized;
            if (AutoRunService.CreateOrUpdateTask(normalized, out var error))
            {
                Status = string.Format(CultureInfo.CurrentCulture, AutoRunCreatedFormat, normalized);
                AutoRunState = string.Format(CultureInfo.CurrentCulture, AutoRunStateOnFormat, normalized);
                AutoRunEnabled = true;
            }
            else
            {
                Status = string.Format(CultureInfo.CurrentCulture, AutoRunErrorFormat, error);
                bool present = AutoRunService.IsTaskPresent();
                AutoRunEnabled = present;
                AutoRunState = present
                    ? string.Format(CultureInfo.CurrentCulture, AutoRunStateOnFormat, AutoRunTime)
                    : AutoRunStateOff;
            }
        }
        else
        {
            if (AutoRunService.RemoveTask(out var error))
            {
                Status = AutoRunRemoved;
                AutoRunState = AutoRunStateOff;
            }
            else if (!AutoRunService.IsTaskPresent())
            {
                Status = AutoRunAbsent;
                AutoRunState = AutoRunStateOff;
            }
            else
            {
                Status = string.Format(CultureInfo.CurrentCulture, AutoRunErrorFormat, error);
                AutoRunState = string.Format(CultureInfo.CurrentCulture, AutoRunStateOnFormat, AutoRunTime);
            }
        }
    }

    private void RaiseAutoRunTexts()
    {
        OnPropertyChanged(nameof(AutoRunTitle));
        OnPropertyChanged(nameof(AutoRunEnableText));
        OnPropertyChanged(nameof(AutoRunTimeLabel));
        OnPropertyChanged(nameof(AutoRunApplyText));
        OnPropertyChanged(nameof(AutoRunHint));
        OnPropertyChanged(nameof(AutoRunStateOnFormat));
        OnPropertyChanged(nameof(AutoRunStateOff));
        OnPropertyChanged(nameof(AutoRunInvalidTime));
        OnPropertyChanged(nameof(AutoRunCreatedFormat));
        OnPropertyChanged(nameof(AutoRunRemoved));
        OnPropertyChanged(nameof(AutoRunAbsent));
        OnPropertyChanged(nameof(AutoRunErrorFormat));
        if (AutoRunEnabled)
            AutoRunState = string.Format(CultureInfo.CurrentCulture, AutoRunStateOnFormat, AutoRunTime);
        else if (!string.IsNullOrEmpty(AutoRunState))
            AutoRunState = AutoRunStateOff;
    }
}
