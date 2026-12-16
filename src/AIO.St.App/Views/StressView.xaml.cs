using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AIO.St.App.Controls;
using AIO.St.App.Localization;
using AIO.St.App.ViewModels;

namespace AIO.St.App.Views;

public partial class StressView : UserControl
{
    private StressViewModel? _vm;

    public StressView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Hook(DataContext as StressViewModel);
        UpdateChart();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Loc.Instance.PropertyChanged -= OnLocChanged;
        if (_vm is not null) _vm.ChartUpdated -= OnChartUpdated;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Hook(e.NewValue as StressViewModel);
        UpdateChart();
    }

    private void Hook(StressViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm is not null) _vm.ChartUpdated -= OnChartUpdated;
        Loc.Instance.PropertyChanged -= OnLocChanged;

        _vm = vm;
        if (_vm is not null) _vm.ChartUpdated += OnChartUpdated;
        Loc.Instance.PropertyChanged += OnLocChanged;
    }

    private void OnLocChanged(object? sender, PropertyChangedEventArgs e) => UpdateChart();

    private void OnChartUpdated()
    {
        // Called from the UI thread (Progress<StressSample> captures the dispatcher context).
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
            var series = new List<ChartSeries>
            {
                new()
                {
                    Name = Loc.Instance["stress_temp_series"],
                    Color = Color.FromRgb(0xF8, 0x51, 0x49),
                    Values = _vm.TempCpuPoints.ToList()
                },
                new()
                {
                    Name = Loc.Instance["stress_load_series"],
                    Color = Color.FromRgb(0x4F, 0x8C, 0xFF),
                    Values = _vm.LoadCpuPoints.ToList()
                },
                new()
                {
                    Name = Loc.Instance["stress_gpu_temp_series"],
                    Color = Color.FromRgb(0xD2, 0x99, 0x22),
                    Values = _vm.TempGpuPoints.ToList()
                }
            };
            Chart.EmptyText = Loc.Instance["stress_idle"];
            Chart.SetSeries(series);
        }
        catch { /* ignore rendering errors */ }
    }
}
