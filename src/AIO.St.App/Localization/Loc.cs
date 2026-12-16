using System.ComponentModel;
using AIO.St.Core.Services;

namespace AIO.St.App.Localization;

/// <summary>
/// Static bridge so XAML can bind localized text:
/// Text="{Binding [nav_dashboard], Source={x:Static loc:Loc.Instance}}"
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    private static Loc? _instance;
    private AppLocalizer _localizer = new(null);

    public static Loc Instance => _instance ??= new Loc();

    private Loc() { }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Called once from MainWindow after the services are created.</summary>
    public void Init(ILocalizer? coreLocalizer)
    {
        _localizer = new AppLocalizer(coreLocalizer);
        RaiseAll();
    }

    public string Culture
    {
        get => _localizer.Culture;
        set
        {
            if (_localizer.Culture == value) return;
            _localizer.Culture = value;
            RaiseAll();
        }
    }

    public string L(string key) => _localizer.L(key);

    public string this[string key] => _localizer.L(key);

    private void RaiseAll()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
    }
}
