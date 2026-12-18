using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.App.Services;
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

public partial class SettingsViewModel : ObservableObject
{
    private readonly ILocalizer _localizer;
    private bool _initialized;
    private bool _syncingLimitText;
    private bool _syncingWebDashToken;

    public LanguageOption[] Languages { get; }
    public PollIntervalOption[] PollIntervals { get; }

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
        WebDashUrl = WebDashboardHost.BuildUrl(WebDashboardHost.LocalIp, WebDashboardHost.Port, WebDashToken);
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
