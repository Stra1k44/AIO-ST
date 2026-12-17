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
        // Called from the UI thread (live timer / Progress<StressSample> capture the dispatcher context).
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
            var key = _vm.SelectedSeries?.Key ?? "both";
            var series = new List<ChartSeries>();

            switch (key)
            {
                case "cpu_temp":
                    series.Add(Series("stress_temp_series", Color.FromRgb(0xF8, 0x51, 0x49), _vm.TempCpuPoints));
                    break;
                case "cpu_load":
                    series.Add(Series("stress_load_series", Color.FromRgb(0x4F, 0x8C, 0xFF), _vm.LoadCpuPoints));
                    break;
                case "gpu_temp":
                    series.Add(Series("stress_gpu_temp_series", Color.FromRgb(0xD2, 0x99, 0x22), _vm.TempGpuPoints));
                    break;
                case "gpu_load":
                    series.Add(Series("stress_gpu_load_series", Color.FromRgb(0x3F, 0xB9, 0x50), _vm.LoadGpuPoints));
                    break;
                case "cpu_clock":
                    series.Add(Series("stress_clock_series", Color.FromRgb(0xA3, 0x71, 0xF7), _vm.ClockCpuPoints));
                    break;
                default:
                    series.Add(Series("stress_temp_series", Color.FromRgb(0xF8, 0x51, 0x49), _vm.TempCpuPoints));
                    series.Add(Series("stress_load_series", Color.FromRgb(0x4F, 0x8C, 0xFF), _vm.LoadCpuPoints));
                    break;
            }

            Chart.EmptyText = Loc.Instance["stress_idle"];
            Chart.SetSeries(series);
        }
        catch { /* ignore rendering errors */ }
    }

    private static ChartSeries Series(string titleKey, Color color, IReadOnlyList<double> values) => new()
    {
        Name = Loc.Instance[titleKey],
        Color = color,
        Values = values.ToList()
    };
}
