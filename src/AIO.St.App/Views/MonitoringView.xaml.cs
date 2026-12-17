using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AIO.St.App.Localization;
using AIO.St.App.ViewModels;

namespace AIO.St.App.Views;

public partial class MonitoringView : UserControl
{
    private static readonly string[] HeaderKeys =
    {
        "mon_col_hardware", "mon_col_name", "mon_col_value", "mon_col_unit", "mon_col_min", "mon_col_max"
    };

    public MonitoringView()
    {
        InitializeComponent();
        Loaded += (_, _) => { ApplyHeaders(); Loc.Instance.PropertyChanged += OnLocChanged; };
        Unloaded += (_, _) => { Loc.Instance.PropertyChanged -= OnLocChanged; };
    }

    private void OnLocChanged(object? sender, PropertyChangedEventArgs e) => ApplyHeaders();

    private void ApplyHeaders()
    {
        try
        {
            for (int i = 0; i < SensorGrid.Columns.Count && i < HeaderKeys.Length; i++)
                SensorGrid.Columns[i].Header = Loc.Instance[HeaderKeys[i]];
        }
        catch { }
    }
}
