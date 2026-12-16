using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using AIO.St.Core.Services;

namespace AIO.St.App.ViewModels;

public partial class SensorRow : ObservableObject
{
    public string Key { get; }
    public string Hardware { get; }
    public string Name { get; }
    public string Unit { get; }
    public SensorKind Kind { get; }

    [ObservableProperty] private double _value;
    [ObservableProperty] private double _min;
    [ObservableProperty] private double _max;

    public SensorRow(string key, SensorItem item)
    {
        Key = key;
        Hardware = item.Hardware ?? string.Empty;
        Name = item.Name ?? string.Empty;
        Unit = item.Unit ?? string.Empty;
        Kind = item.Kind;
        _value = item.Value;
        _min = item.Min;
        _max = item.Max;
    }

    public void Update(SensorItem item)
    {
        Value = item.Value;
        Min = item.Min;
        Max = item.Max;
    }
}

public partial class MonitoringViewModel : ObservableObject
{
    private readonly ISensorService _sensors;
    private readonly Dictionary<string, SensorRow> _map = new();
    private readonly DispatcherTimer _timer;
    private readonly List<double> _chartValues = new();
    private bool _busy;
    private int _intervalMs;

    private const int MaxChartPoints = 300;

    public ObservableCollection<SensorRow> Sensors { get; } = new();

    [ObservableProperty] private SensorRow? _selectedSensor;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private string _countText = string.Empty;
    [ObservableProperty] private bool _hasSensors;

    public event Action? ChartUpdated;

    public IReadOnlyList<double> ChartValues => _chartValues;

    public SensorKind SelectedKind => SelectedSensor?.Kind ?? SensorKind.Temperature;

    public MonitoringViewModel(ISensorService sensors)
    {
        _sensors = sensors;
        _intervalMs = Math.Clamp(AppSettings.PollIntervalMs, 250, 10000);
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(_intervalMs)
        };
        _timer.Tick += OnTick;
        _timer.Start();
        _ = TickAsync();
        Loc.Instance.PropertyChanged += (_, _) => UpdateCountText();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var desired = Math.Clamp(AppSettings.PollIntervalMs, 250, 10000);
        if (desired != _intervalMs)
        {
            _intervalMs = desired;
            _timer.Interval = TimeSpan.FromMilliseconds(desired);
        }
        _ = TickAsync();
    }

    private async Task TickAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            IReadOnlyList<SensorItem>? all = null;
            try
            {
                all = await Task.Run(() =>
                {
                    try
                    {
                        _sensors.Update();
                        return _sensors.GetAll();
                    }
                    catch
                    {
                        return null;
                    }
                });
            }
            catch
            {
                all = null;
            }

            if (all is not null) ApplyRows(all);

            // Append current value of the selected sensor to the chart.
            if (SelectedSensor is not null)
            {
                var key = SelectedSensor.Key;
                if (_map.TryGetValue(key, out var row))
                {
                    _chartValues.Add(double.IsNaN(row.Value) ? 0 : row.Value);
                    if (_chartValues.Count > MaxChartPoints)
                        _chartValues.RemoveRange(0, _chartValues.Count - MaxChartPoints);
                }
                ChartUpdated?.Invoke();
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private void ApplyRows(IReadOnlyList<SensorItem> all)
    {
        var seen = new HashSet<string>();
        foreach (var item in all)
        {
            var key = MakeKey(item);
            seen.Add(key);
            if (_map.TryGetValue(key, out var row))
            {
                row.Update(item);
            }
            else
            {
                row = new SensorRow(key, item);
                _map[key] = row;
                Sensors.Add(row);
            }
        }

        if (Sensors.Count != seen.Count)
        {
            for (int i = Sensors.Count - 1; i >= 0; i--)
            {
                if (!seen.Contains(Sensors[i].Key))
                {
                    _map.Remove(Sensors[i].Key);
                    Sensors.RemoveAt(i);
                }
            }
        }

        // Drop stale map entries defensively.
        if (_map.Count != seen.Count)
        {
            foreach (var key in _map.Keys.Where(k => !seen.Contains(k)).ToList())
                _map.Remove(key);
        }

        HasSensors = Sensors.Count > 0;
        if (!HasSensors) Status = Loc.Instance["mon_no_sensors"];
        else if (Status == Loc.Instance["mon_no_sensors"] || string.IsNullOrEmpty(Status)) Status = string.Empty;

        UpdateCountText();

        if (SelectedSensor is null && Sensors.Count > 0)
            SelectedSensor = Sensors.FirstOrDefault(r => r.Kind == SensorKind.Temperature) ?? Sensors[0];
    }

    private void UpdateCountText()
    {
        CountText = string.Format(Loc.Instance["mon_count"], Sensors.Count);
    }

    partial void OnSelectedSensorChanged(SensorRow? value)
    {
        RebuildChartFromHistory();
        ChartUpdated?.Invoke();
    }

    private void RebuildChartFromHistory()
    {
        _chartValues.Clear();
        var sel = SelectedSensor;
        if (sel is null) return;

        try
        {
            var history = _sensors.GetHistory();
            if (history is null) return;
            foreach (var snap in history)
            {
                if (snap?.Sensors is null) continue;
                foreach (var s in snap.Sensors)
                {
                    if (MakeKey(s) == sel.Key)
                    {
                        _chartValues.Add(double.IsNaN(s.Value) ? 0 : s.Value);
                        break;
                    }
                }
            }
            if (_chartValues.Count > MaxChartPoints)
                _chartValues.RemoveRange(0, _chartValues.Count - MaxChartPoints);
        }
        catch { /* ignore */ }
    }

    private static string MakeKey(SensorItem item)
        => $"{item.Hardware}||{item.Kind}||{item.Name}";

    public void Stop()
    {
        try { _timer.Stop(); } catch { }
    }
}
