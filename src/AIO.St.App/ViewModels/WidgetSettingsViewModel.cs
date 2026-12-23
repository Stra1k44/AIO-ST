namespace AIO.St.App.ViewModels;

/// <summary>
/// Dedicated "Widget" page view-model: same widget settings as SettingsViewModel,
/// but its own type so WPF picks the WidgetSettingsView DataTemplate.
/// </summary>
public sealed class WidgetSettingsViewModel : SettingsViewModel
{
    public WidgetSettingsViewModel(AIO.St.Core.Services.ILocalizer localizer) : base(localizer)
    {
    }
}
