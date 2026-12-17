using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Services;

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

public partial class SettingsViewModel : ObservableObject
{
    private readonly ILocalizer _localizer;
    private bool _initialized;
    private bool _syncingLimitText;

    public LanguageOption[] Languages { get; }
    public PollIntervalOption[] PollIntervals { get; }

    public string PollLabel => Loc.Instance["settings_poll_label"];

    public string PollHint => Loc.Instance["settings_poll_hint"];

    public string ThemeText => Loc.Instance["settings_theme_line"];

    [ObservableProperty] private LanguageOption? _selectedLanguage;
    [ObservableProperty] private int _selectedPollInterval;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private bool _alertsEnabled;
    [ObservableProperty] private string _cpuLimitText = string.Empty;
    [ObservableProperty] private string _gpuLimitText = string.Empty;
    [ObservableProperty] private bool _autoStart;
    [ObservableProperty] private string _reportDir = string.Empty;
    [ObservableProperty] private bool _webDashEnabled;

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
        _initialized = true;
    }

    partial void OnAutoStartChanged(bool value)
    {
        AIO.St.App.Services.AutoStart.Set(value);
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    partial void OnWebDashEnabledChanged(bool value)
    {
        WebDashboardHost.Apply(value);
        if (_initialized) Status = Loc.Instance["settings_saved"];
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
}
