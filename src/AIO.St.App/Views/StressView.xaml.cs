using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AIO.St.App.Controls;
using AIO.St.App.Localization;
using AIO.St.App.Services;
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

    /// <summary>Saves the stress chart as a PNG (2x) into the log folder — attach it to a report or chat.</summary>
    private void OnExportChartPngClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var chart = Chart;
            if (chart.ActualWidth < 20 || chart.ActualHeight < 20) return;

            const double scale = 2.0;
            var bmp = new RenderTargetBitmap(
                (int)System.Math.Ceiling(chart.ActualWidth * scale),
                (int)System.Math.Ceiling(chart.ActualHeight * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(chart);

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));

            var dir = AppPaths.LogDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"chart-{System.DateTime.Now:yyyyMMdd-HHmmss}.png");
            using (var fs = File.Create(path)) enc.Save(fs);

            if (DataContext is StressViewModel vm)
                vm.Status = System.IO.Path.GetFileName(path) + " — " + dir;
        }
        catch { }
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
            var map = new Dictionary<string, (string TitleKey, Color Color, IReadOnlyList<double> Values, string Unit)>
            {
                ["cpu_temp"] = ("stress_series_cpu_temp", Color.FromRgb(0xF8, 0x51, 0x49), _vm.TempCpuPoints, "°C"),
                ["cpu_load"] = ("stress_series_cpu_load", Color.FromRgb(0x4F, 0x8C, 0xFF), _vm.LoadCpuPoints, "%"),
                ["cpu_clock"] = ("stress_series_cpu_clock", Color.FromRgb(0xA3, 0x71, 0xF7), _vm.ClockCpuPoints, "MHz"),
                ["gpu_temp"] = ("stress_series_gpu_temp", Color.FromRgb(0xF0, 0x88, 0x3E), _vm.TempGpuPoints, "°C"),
                ["gpu_load"] = ("stress_series_gpu_load", Color.FromRgb(0x3F, 0xB9, 0x50), _vm.LoadGpuPoints, "%"),
                ["gpu_clock"] = ("stress_series_gpu_clock", Color.FromRgb(0x39, 0xC5, 0xCF), _vm.ClockGpuPoints, "MHz"),
                ["ram"] = ("stress_series_ram", Color.FromRgb(0xD2, 0x99, 0x22), _vm.RamPoints, "%"),
                ["net"] = ("stress_series_net", Color.FromRgb(0xF7, 0x78, 0xBA), _vm.NetPoints, "%"),
            };

            var series = new List<ChartSeries>();
            foreach (var opt in _vm.SeriesOptions)
            {
                if (!opt.IsChecked) continue;
                if (!map.TryGetValue(opt.Key, out var def)) continue;
                series.Add(new ChartSeries
                {
                    Name = Loc.Instance[def.TitleKey],
                    Color = def.Color,
                    Values = def.Values.ToList(),
                    Unit = def.Unit
                });
            }

            Chart.EmptyText = series.Count == 0 ? Loc.Instance["stress_charts_hint"] : Loc.Instance["stress_idle"];
            Chart.SetSeries(series);
        }
        catch { /* ignore rendering errors */ }
    }
}
