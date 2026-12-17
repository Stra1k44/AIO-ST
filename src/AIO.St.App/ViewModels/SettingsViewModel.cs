using CommunityToolkit.Mvvm.ComponentModel;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Services;

namespace AIO.St.App.ViewModels;

public sealed class LanguageOption
{
    public string Code { get; }
    public string Title { get; }
    public LanguageOption(string code, string title) { Code = code; Title = title; }
    public override string ToString() => Title;
}

public sealed class PollIntervalOption
{
    public int Value { get; }
    public string Title { get; }
    public PollIntervalOption(int value, string title) { Value = value; Title = title; }
    public override string ToString() => Title;
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly ILocalizer _localizer;
    private bool _initialized;

    public LanguageOption[] Languages { get; } =
    {
        new("ru", "Русский"),
        new("en", "English")
    };

    public PollIntervalOption[] PollIntervals { get; } =
    {
        new(500, "500 мс (0,5 с)"),
        new(1000, "1000 мс (1 с)"),
        new(2000, "2000 мс (2 с)")
    };

    private bool IsEnglish => string.Equals(_localizer.Culture, "en", StringComparison.OrdinalIgnoreCase);

    public string PollLabel => IsEnglish
        ? "Sensor polling interval, ms (1000 = 1 second)"
        : "Интервал опроса датчиков, мс (1000 = 1 секунда)";

    public string PollHint => IsEnglish
        ? "500 ms = 0.5 s · 1000 ms = 1 s · 2000 ms = 2 s"
        : "500 мс = 0,5 с · 1000 мс = 1 с · 2000 мс = 2 с";

    public string ThemeText => IsEnglish ? "Theme: dark" : "Тема: тёмная";

    [ObservableProperty] private LanguageOption? _selectedLanguage;
    [ObservableProperty] private int _selectedPollInterval;
    [ObservableProperty] private string _status = string.Empty;

    public SettingsViewModel(ILocalizer localizer)
    {
        _localizer = localizer;
        var code = string.Equals(localizer.Culture, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ru";
        _selectedLanguage = Languages.FirstOrDefault(l => l.Code == code) ?? Languages[0];
        _selectedPollInterval = PollIntervals.Any(p => p.Value == AppSettings.PollIntervalMs) ? AppSettings.PollIntervalMs : 1000;
        _initialized = true;
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (value is null) return;
        try { _localizer.Culture = value.Code; } catch { }
        Loc.Instance.Culture = value.Code;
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
}
