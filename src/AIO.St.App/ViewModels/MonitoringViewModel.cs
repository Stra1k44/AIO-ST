using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Threading;
using AIO.St.App.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

    public string Label => $"{Hardware} · {Name} ({Unit})".Trim();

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

public partial class ChartSlot : ObservableObject
{
    public List<double> Values { get; } = new();

    [ObservableProperty] private SensorRow? _selectedSensor;
    [ObservableProperty] private IReadOnlyList<ChartSeries> _series = Array.Empty<ChartSeries>();
    [ObservableProperty] private double _chartHeight = 150;
    [ObservableProperty] private bool _isExpanded;

    partial void OnSelectedSensorChanged(SensorRow? value)
    {
        // A new sensor starts from a clean chart.
        Values.Clear();
        RebuildSeries();
    }

    [RelayCommand]
    private void ToggleExpand()
    {
        IsExpanded = !IsExpanded;
        ChartHeight = IsExpanded ? 340 : 150;
    }

    public void RebuildSeries()
    {
        var sel = SelectedSensor;
        if (sel is null)
        {
            Series = Array.Empty<ChartSeries>();
            return;
        }

        var copy = new List<double>(Values);
        Series = new[]
        {
            new ChartSeries
            {
                Name = $"{sel.Hardware} · {sel.Name} ({sel.Unit})".Trim(),
                Color = ColorFor(sel.Kind),
                Values = copy,
                Kind = sel.Kind,
                Unit = sel.Unit
            }
        };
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

public partial class MonitoringViewModel : ObservableObject
{
    private readonly ISensorService _sensors;
    private readonly Dictionary<string, SensorRow> _map = new();
    private readonly DispatcherTimer _timer;
    private bool _busy;
    private bool _defaultsApplied;
    private int _intervalMs;

    private const int MaxChartPoints = 300;
    private const int DefaultSlots = 4;
    public const int MaxSlots = 10;

    public ObservableCollection<SensorRow> Sensors { get; } = new();
    public ObservableCollection<ChartSlot> Slots { get; } = new();

    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private string _countText = string.Empty;
    [ObservableProperty] private bool _hasSensors;

    public event Action? ChartUpdated;

    public MonitoringViewModel(ISensorService sensors)
    {
        _sensors = sensors;
        _intervalMs = Math.Clamp(AppSettings.PollIntervalMs, 250, 10000);

        for (int i = 0; i < DefaultSlots; i++)
            Slots.Add(NewSlot());

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(_intervalMs)
        };
        _timer.Tick += OnTick;
        _timer.Start();
        _ = TickAsync();
        Loc.Instance.PropertyChanged += (_, _) =>
        {
            UpdateCountText();
            OnPropertyChanged(nameof(SlotEmptyText));
            if (!HasSensors) Status = Loc.Instance["mon_no_sensors"];
        };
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

            // Append the current value of each slot's sensor to its own series.
            foreach (var slot in Slots)
            {
                var sel = slot.SelectedSensor;
                if (sel is null) continue;

                var row = _map.TryGetValue(sel.Key, out var current) ? current : sel;
                var v = row.Value;
                slot.Values.Add(double.IsNaN(v) || double.IsInfinity(v) ? 0 : v);
                if (slot.Values.Count > MaxChartPoints)
                    slot.Values.RemoveRange(0, slot.Values.Count - MaxChartPoints);
                slot.RebuildSeries();
            }

            ChartUpdated?.Invoke();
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

        if (!_defaultsApplied && Sensors.Count > 0)
        {
            _defaultsApplied = true;
            ApplyDefaultSlots();
        }
    }

    private void ApplyDefaultSlots()
    {
        if (Slots.Count < DefaultSlots) return;

        Slots[0].SelectedSensor =
            Sensors.FirstOrDefault(r => r.Kind == SensorKind.Temperature &&
                                        r.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
            ?? Sensors.FirstOrDefault(r => r.Kind == SensorKind.Temperature);

        Slots[1].SelectedSensor =
            Sensors.FirstOrDefault(r => r.Kind == SensorKind.Load &&
                                        r.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
            ?? Sensors.FirstOrDefault(r => r.Kind == SensorKind.Load);

        Slots[2].SelectedSensor = Sensors.FirstOrDefault(r => r.Kind == SensorKind.Voltage)
                                   ?? Sensors.FirstOrDefault(r => r.Kind == SensorKind.Power);

        Slots[3].SelectedSensor = Sensors.FirstOrDefault(r => r.Kind == SensorKind.Fan);
    }

    public string SlotEmptyText => Loc.Instance["mon_slot_empty"];

    private ChartSlot NewSlot()
    {
        var slot = new ChartSlot();
        slot.ChartHeight = 150;
        return slot;
    }

    /// <summary>Adds another chart card on the right (up to MaxSlots).</summary>
    [RelayCommand]
    private void AddSlot()
    {
        if (Slots.Count >= MaxSlots) return;
        Slots.Add(NewSlot());
    }

    /// <summary>Removes a chart card (at least one stays).</summary>
    [RelayCommand]
    private void RemoveSlot(ChartSlot? slot)
    {
        if (slot is null || Slots.Count <= 1) return;
        Slots.Remove(slot);
    }

    private void UpdateCountText()
    {
        CountText = string.Format(Loc.Instance["mon_count"], Sensors.Count);
    }

    private static string MakeKey(SensorItem item)
        => $"{item.Hardware}||{item.Kind}||{item.Name}";

    [RelayCommand]
    private void ExportCsv()
    {
        try
        {
            IReadOnlyList<SensorSnapshot>? history = null;
            try { history = _sensors.GetHistory(); } catch { history = null; }

            if (history is null || history.Count == 0)
            {
                if (Sensors.Count == 0)
                {
                    Status = Loc.Instance["mon_export_empty"];
                    return;
                }

                // No history yet: export the current readings as a single snapshot.
                var snap = new SensorSnapshot { Time = DateTime.Now };
                foreach (var r in Sensors)
                {
                    snap.Sensors.Add(new SensorItem
                    {
                        Hardware = r.Hardware,
                        Name = r.Name,
                        Unit = r.Unit,
                        Kind = r.Kind,
                        Value = r.Value,
                        Min = r.Min,
                        Max = r.Max
                    });
                }
                history = new[] { snap };
            }

            var dir = AppPaths.LogDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"sensors-{DateTime.Now:yyyyMMdd-HHmmss}.csv");

            var sb = new StringBuilder();
            sb.Append("Time;Hardware;Name;Value;Unit\r\n");

            var inv = CultureInfo.InvariantCulture;
            foreach (var snap in history)
            {
                if (snap?.Sensors is null) continue;
                var time = snap.Time.ToString("yyyy-MM-dd HH:mm:ss", inv);
                foreach (var s in snap.Sensors)
                {
                    if (s is null) continue;
                    var v = s.Value;
                    var valueText = double.IsNaN(v) || double.IsInfinity(v)
                        ? string.Empty
                        : v.ToString("0.###", inv);
                    sb.Append(CsvField(time)).Append(';')
                      .Append(CsvField(s.Hardware)).Append(';')
                      .Append(CsvField(s.Name)).Append(';')
                      .Append(CsvField(valueText)).Append(';')
                      .Append(CsvField(s.Unit)).Append("\r\n");
                }
            }

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            Status = string.Format(Loc.Instance["mon_export_saved"], path);
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["mon_export_error"], ex.Message);
        }
    }

    private static string CsvField(string? value)
    {
        var s = value ?? string.Empty;
        if (s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) < 0) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    public void Stop()
    {
        try { _timer.Stop(); } catch { }
    }
}
