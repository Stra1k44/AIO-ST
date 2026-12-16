using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AIO.St.App.Controls;
using AIO.St.App.Localization;
using AIO.St.App.ViewModels;
using AIO.St.Core.Models;

namespace AIO.St.App.Views;

public partial class MonitoringView : UserControl
{
    private static readonly string[] HeaderKeys =
    {
        "mon_col_hardware", "mon_col_name", "mon_col_value", "mon_col_unit", "mon_col_min", "mon_col_max"
    };

    private MonitoringViewModel? _vm;

    public MonitoringView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;
    }

    private void SensorGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is MonitoringViewModel vm && SensorGrid.SelectedItem is SensorRow row)
            vm.SelectedSensor = row;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyHeaders();
        Hook(DataContext as MonitoringViewModel);
        UpdateChart();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loc.Instance.PropertyChanged -= OnLocChanged;
        if (_vm is not null) _vm.ChartUpdated -= OnChartUpdated;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Hook(e.NewValue as MonitoringViewModel);
        UpdateChart();
    }

    private void Hook(MonitoringViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm is not null) _vm.ChartUpdated -= OnChartUpdated;
        Loc.Instance.PropertyChanged -= OnLocChanged;

        _vm = vm;
        if (_vm is not null) _vm.ChartUpdated += OnChartUpdated;
        Loc.Instance.PropertyChanged += OnLocChanged;
    }

    private void OnLocChanged(object? sender, PropertyChangedEventArgs e)
    {
        ApplyHeaders();
        UpdateChart();
    }

    private void ApplyHeaders()
    {
        try
        {
            for (int i = 0; i < SensorGrid.Columns.Count && i < HeaderKeys.Length; i++)
                SensorGrid.Columns[i].Header = Loc.Instance[HeaderKeys[i]];
        }
        catch { }
    }

    private void OnChartUpdated()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(UpdateChart));
            return;
        }
        UpdateChart();
    }

    private void UpdateChart()
    {
        if (_vm is null || Chart is null) return;
        try
        {
            var sel = _vm.SelectedSensor;
            var color = ColorFor(_vm.SelectedKind);
            var name = sel is null
                ? string.Empty
                : $"{sel.Hardware} · {sel.Name} ({sel.Unit})".Trim();
            Chart.EmptyText = Loc.Instance["mon_select"];
            Chart.SetSeries(new[]
            {
                new ChartSeries
                {
                    Name = name,
                    Color = color,
                    Values = _vm.ChartValues.ToList()
                }
            });
        }
        catch { }
    }

    private static Color ColorFor(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => Color.FromRgb(0xF8, 0x51, 0x49),
        SensorKind.Load => Color.FromRgb(0x4F, 0x8C, 0xFF),
        SensorKind.Clock => Color.FromRgb(0xA3, 0x71, 0xF7),
        SensorKind.Power => Color.FromRgb(0xD2, 0x99, 0x22),
        SensorKind.Fan => Color.FromRgb(0x3F, 0xB9, 0x50),
        SensorKind.Voltage => Color.FromRgb(0x39, 0xC5, 0xCF),
        _ => Color.FromRgb(0x8B, 0x95, 0xA7)
    };
}
