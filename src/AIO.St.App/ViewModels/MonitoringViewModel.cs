using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Data;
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
    [ObservableProperty] private double _average;

    /// <summary>Checked in the sensor table -> this sensor has its chart on the right.</summary>
    [ObservableProperty] private bool _inChart;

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
        _average = item.Value;
    }

    public void Update(SensorItem item)
    {
        Value = item.Value;
        Min = item.Min;
        Max = item.Max;
    }

    public void Update(SensorItem item, MonitoringStats stats)
    {
        Value = item.Value;
        Min = stats.Min;
        Max = stats.Max;
        Average = stats.Average;
    }

    /// <summary>Zeroes the displayed stats after a manual reset (the next tick starts fresh).</summary>
    public void ResetStats()
    {
        Min = 0;
        Max = 0;
        Average = 0;
    }
}

public partial class ChartSlot : ObservableObject
{
    public List<double> Values { get; } = new();
    public List<DateTime> Times { get; } = new();

    [ObservableProperty] private SensorRow? _selectedSensor;
    [ObservableProperty] private IReadOnlyList<ChartSeries> _series = Array.Empty<ChartSeries>();
    [ObservableProperty] private double _chartHeight = 150;
    [ObservableProperty] private bool _isExpanded;

    partial void OnSelectedSensorChanged(SensorRow? value)
    {
        // A new sensor starts from a clean chart.
        Values.Clear();
        Times.Clear();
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
                Name = $"{sel.Name} ({sel.Unit})".Trim(),
                Color = ColorFor(sel.Kind),
                Values = copy,
                Kind = sel.Kind,
                Unit = sel.Unit,
                Times = Times.Count > 0 ? new List<DateTime>(Times) : null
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
    private bool _syncing;
    private int _intervalMs;

    // ---- cumulative stats (Min/Max/Average since start or last reset) ----
    private readonly Dictionary<string, MonitoringStats> _stats = new();
    private DateTime? _resetAt;

    // ---- auto CSV writer ----
    private string? _autoCsvPath;
    private DateTime _lastAutoCsv = DateTime.MinValue;

    private const int MaxChartPoints = 300;
    private const int DefaultSlots = 4;
    public const int MaxSlots = 12;

    public ObservableCollection<SensorRow> Sensors { get; } = new();
    public ObservableCollection<ChartSlot> Slots { get; } = new();

    /// <summary>Filtered view bound to the table; hidden rows still update and keep their checkboxes.</summary>
    public ICollectionView SensorsView { get; }

    /// <summary>Intervals offered by the auto-CSV selector, seconds.</summary>
    public IReadOnlyList<int> AutoCsvIntervals { get; } = new[] { 1, 5, 10, 30, 60 };

    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private string _countText = string.Empty;
    [ObservableProperty] private bool _hasSensors;
    [ObservableProperty] private string _filterText = string.Empty;
    [ObservableProperty] private string _resetInfo = string.Empty;
    [ObservableProperty] private bool _autoCsvEnabled;
    [ObservableProperty] private int _autoCsvInterval = 5;
    [ObservableProperty] private string _autoCsvStatus = string.Empty;

    /// <summary>How many chart columns the right panel fits (1/2/3) — updated by the view on resize.</summary>
    [ObservableProperty] private int _chartColumns = 1;

    public event Action? ChartUpdated;

    public MonitoringViewModel(ISensorService sensors)
    {
        _sensors = sensors;
        _intervalMs = Math.Clamp(AppSettings.PollIntervalMs, 250, 10000);

        for (int i = 0; i < DefaultSlots; i++)
            Slots.Add(NewSlot());

        SensorsView = CollectionViewSource.GetDefaultView(Sensors);
        SensorsView.Filter = o => o is SensorRow row && MonitorFilter.Matches(row.Hardware, row.Name, FilterText);
        UpdateResetInfo();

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
            UpdateResetInfo();
            OnPropertyChanged(nameof(SlotEmptyText));
            if (!HasSensors) Status = Loc.Instance["mon_no_sensors"];
        };
    }

    partial void OnFilterTextChanged(string value)
    {
        try { SensorsView?.Refresh(); } catch { }
        UpdateCountText();
    }

    partial void OnAutoCsvEnabledChanged(bool value)
    {
        if (value) StartAutoCsv();
        else StopAutoCsv();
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

            if (all is not null)
            {
                ApplyRows(all);
                AppendHistory();
                AutoCsvTick();
            }

            // Append the current value of each slot's sensor to its own series.
            foreach (var slot in Slots)
            {
                var sel = slot.SelectedSensor;
                if (sel is null) continue;

                var row = _map.TryGetValue(sel.Key, out var current) ? current : sel;
                var v = row.Value;
                slot.Values.Add(double.IsNaN(v) || double.IsInfinity(v) ? 0 : v);
                slot.Times.Add(DateTime.Now);
                if (slot.Values.Count > MaxChartPoints)
                {
                    slot.Values.RemoveRange(0, slot.Values.Count - MaxChartPoints);
                    slot.Times.RemoveRange(0, slot.Times.Count - MaxChartPoints);
                }
                slot.RebuildSeries();
            }

            ChartUpdated?.Invoke();
        }
        finally
        {
            _busy = false;
        }
    }

    // ---- auto-saved monitoring history: log\monitor-history-YYYYMMDD.csv (time;hardware;sensor;value;unit) ----
    private DateTime _lastHistoryWrite = DateTime.MinValue;

    private void AppendHistory()
    {
        var now = DateTime.Now;
        if ((now - _lastHistoryWrite).TotalSeconds < 5) return;
        _lastHistoryWrite = now;
        try
        {
            var dir = AppPaths.LogDir;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"monitor-history-{now:yyyyMMdd}.csv");
            var sb = new StringBuilder();
            if (!File.Exists(file)) sb.AppendLine("time;hardware;sensor;value;unit");
            var ts = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            foreach (var slot in Slots)
            {
                var s = slot.SelectedSensor;
                if (s is null) continue;
                sb.Append(ts).Append(';')
                  .Append(CleanField(s.Hardware)).Append(';')
                  .Append(CleanField(s.Name)).Append(';')
                  .Append(s.Value.ToString("0.##", CultureInfo.InvariantCulture)).Append(';')
                  .Append(CleanField(s.Unit)).AppendLine();
            }
            if (sb.Length > 0) File.AppendAllText(file, sb.ToString(), new UTF8Encoding(false));
        }
        catch { /* history is best-effort */ }
    }

    private static string CleanField(string? s)
        => string.IsNullOrEmpty(s) ? string.Empty : s.Replace(';', ',').Replace('\n', ' ').Replace('\r', ' ');

    private void ApplyRows(IReadOnlyList<SensorItem> all)
    {
        var seen = new HashSet<string>();
        foreach (var item in all)
        {
            var key = MakeKey(item);
            seen.Add(key);
            if (_map.TryGetValue(key, out var row))
            {
                var st = StatsFor(key);
                st.Add(item.Value);
                row.Update(item, st);
            }
            else
            {
                row = new SensorRow(key, item);
                var st = StatsFor(key);
                st.Add(item.Value);
                row.Update(item, st);
                row.PropertyChanged += OnSensorRowChanged;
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
                    _stats.Remove(Sensors[i].Key);
                    Sensors.RemoveAt(i);
                }
            }
        }

        // Drop stale map entries defensively.
        if (_map.Count != seen.Count)
        {
            foreach (var key in _map.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                _map.Remove(key);
                _stats.Remove(key);
            }
        }

        HasSensors = Sensors.Count > 0;
        if (!HasSensors) Status = Loc.Instance["mon_no_sensors"];
        else if (Status == Loc.Instance["mon_no_sensors"] || string.IsNullOrEmpty(Status)) Status = string.Empty;

        UpdateCountText();

        if (!_defaultsApplied && Sensors.Count > 0)
        {
            _defaultsApplied = true;
            LoadOrApplyDefaultSlots();
        }
    }

    private const string SlotsFile = "monitor-slots.json";

    private sealed class SlotsFileDto
    {
        public List<string> slots { get; set; } = new();
    }

    /// <summary>Restores the saved set of charts (sensor keys); falls back to the defaults on first run.</summary>
    private void LoadOrApplyDefaultSlots()
    {
        try
        {
            var path = Path.Combine(AppPaths.LogDir, SlotsFile);
            if (File.Exists(path))
            {
                var dto = System.Text.Json.JsonSerializer.Deserialize<SlotsFileDto>(File.ReadAllText(path));
                var keys = dto?.slots ?? new List<string>();
                _syncing = true;
                try
                {
                    foreach (var key in keys)
                    {
                        if (Slots.Count >= MaxSlots) break;
                        var row = Sensors.FirstOrDefault(r => r.Key == key);
                        if (row is null) continue;
                        var slot = Slots.FirstOrDefault(s => s.SelectedSensor is null) ?? NewSlot();
                        if (!Slots.Contains(slot)) Slots.Add(slot);
                        slot.SelectedSensor = row;
                    }
                }
                finally { _syncing = false; }
                SyncChecks();
                return;
            }
        }
        catch { /* corrupted file -> fall back to defaults */ }

        ApplyDefaultSlots();
    }

    /// <summary>Persists the current chart set so the same sensors come back on the next start.</summary>
    private void SaveSlots()
    {
        try
        {
            var dir = AppPaths.LogDir;
            Directory.CreateDirectory(dir);
            var dto = new SlotsFileDto
            {
                slots = Slots.Where(s => s.SelectedSensor is not null).Select(s => s.SelectedSensor!.Key).ToList()
            };
            File.WriteAllText(Path.Combine(dir, SlotsFile), System.Text.Json.JsonSerializer.Serialize(dto));
        }
        catch { }
    }

    private void ApplyDefaultSlots()
    {
        if (Slots.Count < DefaultSlots) return;

        _syncing = true;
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
        _syncing = false;
        SyncChecks();
    }

    // ---- Checkbox <-> chart slot sync (sensor table) ----

    private void OnSensorRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_syncing) return;
        if (e.PropertyName != nameof(SensorRow.InChart) || sender is not SensorRow row) return;

        _syncing = true;
        try
        {
            if (row.InChart) EnsureSlotFor(row);
            else RemoveSlotsFor(row);
        }
        finally { _syncing = false; }
        SaveSlots();
    }

    private void OnSlotChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_syncing) return;
        if (e.PropertyName != nameof(ChartSlot.SelectedSensor)) return;
        SyncChecks();
        SaveSlots();
    }

    /// <summary>Sets the table checkboxes to match the currently shown chart slots.</summary>
    private void SyncChecks()
    {
        bool prev = _syncing;
        _syncing = true;
        try
        {
            foreach (var row in Sensors)
                row.InChart = Slots.Any(s => ReferenceEquals(s.SelectedSensor, row));
        }
        finally { _syncing = prev; }
    }

    private void EnsureSlotFor(SensorRow row)
    {
        if (Slots.Any(s => ReferenceEquals(s.SelectedSensor, row))) return;
        if (Slots.Count >= MaxSlots)
        {
            row.InChart = false; // limit reached — keep the checkbox off
            return;
        }

        var slot = Slots.FirstOrDefault(s => s.SelectedSensor is null) ?? NewSlot();
        if (!Slots.Contains(slot)) Slots.Add(slot);
        slot.SelectedSensor = row;
    }

    private void RemoveSlotsFor(SensorRow row)
    {
        for (int i = Slots.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(Slots[i].SelectedSensor, row))
                Slots.RemoveAt(i);
        }
    }

    public string SlotEmptyText => Loc.Instance["mon_slot_empty"];

    private ChartSlot NewSlot()
    {
        var slot = new ChartSlot();
        slot.ChartHeight = 150;
        slot.PropertyChanged += OnSlotChanged;
        return slot;
    }

    /// <summary>Adds another chart card on the right (up to MaxSlots).</summary>
    [RelayCommand]
    private void AddSlot()
    {
        if (Slots.Count >= MaxSlots) return;
        Slots.Add(NewSlot());
        SaveSlots();
    }

    /// <summary>Removes a chart card (at least one stays).</summary>
    [RelayCommand]
    private void RemoveSlot(ChartSlot? slot)
    {
        if (slot is null) return;
        Slots.Remove(slot);
        SyncChecks();
        SaveSlots();
    }

    private void UpdateCountText()
    {
        int total = Sensors.Count;
        bool filtered = !string.IsNullOrWhiteSpace(FilterText);
        int shown = filtered
            ? Sensors.Count(r => MonitorFilter.Matches(r.Hardware, r.Name, FilterText))
            : total;
        CountText = MonitorFilter.CountText(total, shown, filtered,
            Loc.Instance["mon_count"], Loc.Instance["mon_count_filtered"]);
    }

    private MonitoringStats StatsFor(string key)
    {
        if (!_stats.TryGetValue(key, out var stats))
        {
            stats = new MonitoringStats();
            _stats[key] = stats;
        }
        return stats;
    }

    private void UpdateResetInfo()
    {
        ResetInfo = _resetAt is null
            ? Loc.Instance["mon_since_start"]
            : string.Format(Loc.Instance["mon_reset_at"], _resetAt.Value.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
    }

    /// <summary>Zeroes Min/Max/Average for every sensor and restarts accumulation.</summary>
    [RelayCommand]
    private void ResetStats()
    {
        _stats.Clear();
        _resetAt = DateTime.Now;
        foreach (var row in Sensors) row.ResetStats();
        UpdateResetInfo();
        Status = ResetInfo;
    }

    // ---- auto CSV: <ReportsDir or log>\\monitor-auto-YYYYMMDD-HHMMSS.csv, appended each tick ----

    private static string AutoCsvDir()
    {
        var custom = AppSettings.ReportDir;
        if (!string.IsNullOrWhiteSpace(custom)) return custom.Trim();
        return AppPaths.LogDir;
    }

    private void StartAutoCsv()
    {
        try
        {
            var dir = AutoCsvDir();
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"monitor-auto-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
            File.WriteAllText(path, MonitorCsv.AutoHeader + "\r\n", new UTF8Encoding(true));
            _autoCsvPath = path;
            _lastAutoCsv = DateTime.MinValue;
            AutoCsvStatus = string.Format(Loc.Instance["mon_autocsv_on"], path);
            Status = AutoCsvStatus;
        }
        catch (Exception ex)
        {
            _autoCsvPath = null;
            AutoCsvStatus = string.Format(Loc.Instance["mon_autocsv_error"], ex.Message);
            Status = AutoCsvStatus;
            AutoCsvEnabled = false;
        }
    }

    private void StopAutoCsv()
    {
        if (_autoCsvPath is not null)
        {
            AutoCsvStatus = Loc.Instance["mon_autocsv_off"];
            Status = AutoCsvStatus;
        }
        _autoCsvPath = null;
    }

    private void AutoCsvTick()
    {
        if (!AutoCsvEnabled || _autoCsvPath is null) return;
        var now = DateTime.Now;
        int interval = Math.Max(1, AutoCsvInterval);
        if (_lastAutoCsv != DateTime.MinValue && (now - _lastAutoCsv).TotalSeconds < interval) return;
        _lastAutoCsv = now;
        try
        {
            var sb = new StringBuilder();
            foreach (var r in Sensors)
                sb.AppendLine(MonitorCsv.Line(now, r.Hardware, r.Name, r.Value, r.Unit, r.Min, r.Max, r.Average));
            if (sb.Length == 0) return;
            using var writer = new StreamWriter(_autoCsvPath, append: true, new UTF8Encoding(false)) { AutoFlush = true };
            writer.Write(sb.ToString());
            writer.Flush();
        }
        catch (Exception ex)
        {
            AutoCsvStatus = string.Format(Loc.Instance["mon_autocsv_error"], ex.Message);
            Status = AutoCsvStatus;
            AutoCsvEnabled = false;
        }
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
