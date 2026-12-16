using System.ComponentModel;
using System.Windows.Controls;
using AIO.St.App.Localization;

namespace AIO.St.App.Views;

public partial class DashboardView : UserControl
{
    private static readonly string[] SmartKeys =
    {
        "smart_model", "smart_media", "smart_size", "smart_health", "smart_hours",
        "smart_wear", "smart_read_err", "smart_write_err", "smart_temp"
    };

    private static readonly string[] EventKeys =
    {
        "dash_event_time", "dash_event_provider", "dash_event_level", "dash_event_message"
    };

    public DashboardView()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyLocalization();
        Unloaded += (_, _) => Loc.Instance.PropertyChanged -= OnLocChanged;
        Loc.Instance.PropertyChanged += OnLocChanged;
    }

    private void OnLocChanged(object? sender, PropertyChangedEventArgs e) => ApplyLocalization();

    private void ApplyLocalization()
    {
        try
        {
            for (int i = 0; i < SmartGrid.Columns.Count && i < SmartKeys.Length; i++)
                SmartGrid.Columns[i].Header = Loc.Instance[SmartKeys[i]];

            for (int i = 0; i < EventGrid.Columns.Count && i < EventKeys.Length; i++)
                EventGrid.Columns[i].Header = Loc.Instance[EventKeys[i]];
        }
        catch { /* view may be unloading */ }
    }
}
