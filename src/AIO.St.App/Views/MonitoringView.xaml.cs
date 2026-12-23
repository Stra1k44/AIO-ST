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
        "mon_col_chart", "mon_col_hardware", "mon_col_name", "mon_col_value", "mon_col_avg", "mon_col_unit", "mon_col_min", "mon_col_max"
    };

    public MonitoringView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ApplyHeaders();
            Loc.Instance.PropertyChanged += OnLocChanged;
            UpdateColumns();
        };
        Unloaded += (_, _) => { Loc.Instance.PropertyChanged -= OnLocChanged; };
        ChartsScroller.SizeChanged += (_, _) => UpdateColumns();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>1/2/3 chart columns depending on the width of the charts panel.</summary>
    private void UpdateColumns()
    {
        try
        {
            if (DataContext is not MonitoringViewModel vm) return;
            double w = ChartsScroller.ActualWidth;
            int cols = w >= 840 ? 3 : (w >= 540 ? 2 : 1);
            if (vm.ChartColumns != cols) vm.ChartColumns = cols;
        }
        catch { }
    }

    private void OnLocChanged(object? sender, PropertyChangedEventArgs e) => ApplyHeaders();

    private void OnDataContextChanged(object? sender, DependencyPropertyChangedEventArgs e) => UpdateColumns();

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
