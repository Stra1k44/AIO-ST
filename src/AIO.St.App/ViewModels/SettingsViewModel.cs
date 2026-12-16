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

    public int[] PollIntervals { get; } = { 500, 1000, 2000 };

    [ObservableProperty] private LanguageOption? _selectedLanguage;
    [ObservableProperty] private int _selectedPollInterval;
    [ObservableProperty] private string _status = string.Empty;

    public SettingsViewModel(ILocalizer localizer)
    {
        _localizer = localizer;
        var code = string.Equals(localizer.Culture, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ru";
        _selectedLanguage = Languages.FirstOrDefault(l => l.Code == code) ?? Languages[0];
        _selectedPollInterval = PollIntervals.Contains(AppSettings.PollIntervalMs) ? AppSettings.PollIntervalMs : 1000;
        _initialized = true;
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (value is null) return;
        try { _localizer.Culture = value.Code; } catch { }
        Loc.Instance.Culture = value.Code;
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }

    partial void OnSelectedPollIntervalChanged(int value)
    {
        if (value <= 0) value = 1000;
        AppSettings.PollIntervalMs = value;
        if (_initialized) Status = Loc.Instance["settings_saved"];
    }
}
