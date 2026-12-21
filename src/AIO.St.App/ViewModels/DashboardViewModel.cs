using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Controls;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;

namespace AIO.St.App.ViewModels;

/// <summary>Display row for the SMART grid: counters show "н/д" when unavailable.</summary>
public sealed class SmartRow
{
    public string Model { get; set; } = "";
    public string MediaType { get; set; } = "";
    public string SizeGb { get; set; } = "";
    public string Health { get; set; } = "";
    public string PowerOnHours { get; set; } = "";
    public string Wear { get; set; } = "";
    public string ReadErrors { get; set; } = "";
    public string WriteErrors { get; set; } = "";
    public string TemperatureC { get; set; } = "";

    /// <summary>
    /// Счётчики недоступны, только если нет никаких данных: температура 0,
    /// износ 0 и часы работы не отданы (0 или -1). Если температура есть —
    /// данные считаются доступными.
    /// </summary>
    public static bool CountersUnavailable(SmartInfo s) => s.CountersUnavailable;

    public static SmartRow From(SmartInfo s)
    {
        bool na = CountersUnavailable(s);
        bool temp = s.TemperatureC > 0;
        var naText = Loc.Instance["common_na"];
        return new SmartRow
        {
            Model = s.Model ?? "",
            MediaType = string.IsNullOrWhiteSpace(s.MediaType) ? "—" : s.MediaType,
            SizeGb = s.SizeGb > 0 ? s.SizeGb.ToString() : "—",
            Health = string.IsNullOrWhiteSpace(s.Health) ? "—" : s.Health,
            PowerOnHours = s.PowerOnHours < 0 ? "—" : na ? naText : s.PowerOnHours.ToString(),
            Wear = na ? naText : $"{s.Wear}%",
            ReadErrors = s.ReadErrors < 0 ? "—" : na ? naText : s.ReadErrors.ToString(),
            WriteErrors = s.WriteErrors < 0 ? "—" : na ? naText : s.WriteErrors.ToString(),
            TemperatureC = temp ? $"{s.TemperatureC} °C" : na ? naText : "—"
        };
    }
}

/// <summary>Display row for one Health Score axis: 0..100, bar width (100 = 160 px) and colour.</summary>
public sealed class HealthAxisRow
{
    public string Title { get; set; } = "";
    public int Score { get; set; }
    public string ScoreText { get; set; } = "—";
    public bool HasData { get; set; }
    public double BarWidth { get; set; }
    public Brush FillBrush { get; set; } = Brushes.Gray;
}

public partial class DashboardViewModel : ObservableObject
{
    private readonly IHardwareCollector _hardware;
    private readonly ISmartService _smart;
    private readonly IEventLogService _events;
    private readonly ISensorService _sensors;
    private readonly IVerdictService _verdict = new VerdictService();
    private readonly HealthScoreService _healthScore = new();
    private readonly HealthHistoryService _healthHistory = new();

    /// <summary>Auto-save cooldown: identical consecutive checks within this window are not duplicated.</summary>
    private const double AutoSaveCooldownSeconds = 60;

    private HealthScoreResult? _healthResult;
    private double? _snapCpuTemp;
    private double? _snapGpuTemp;
    private int? _snapDiskWear;
    private string _snapVerdictOverall = VerdictStatus.Unknown.ToString();

    public ObservableCollection<SmartRow> SmartItems { get; } = new();
    public ObservableCollection<string> TopProviders { get; } = new();
    public ObservableCollection<EventGroup> EventGroups { get; } = new();
    public ObservableCollection<EventItem> EventItems { get; } = new();
    public ObservableCollection<VerdictItem> VerdictItems { get; } = new();

    /// <summary>Health Score breakdown rows (SMART / Стресс-тесты / Датчики / Журнал / Батарея + Устройства).</summary>
    public ObservableCollection<HealthAxisRow> HealthAxes { get; } = new();

    [ObservableProperty] private string _board = string.Empty;
    [ObservableProperty] private string _bios = string.Empty;
    [ObservableProperty] private string _cpu = string.Empty;
    [ObservableProperty] private string _ram = string.Empty;
    [ObservableProperty] private string _ramModules = string.Empty;
    [ObservableProperty] private string _disks = string.Empty;
    [ObservableProperty] private string _gpus = string.Empty;
    [ObservableProperty] private string _os = string.Empty;
    [ObservableProperty] private string _host = string.Empty;

    [ObservableProperty] private int _totalErrors;
    [ObservableProperty] private int _totalWarnings;
    [ObservableProperty] private int _wheaErrors;
    [ObservableProperty] private string _wheaErrorsText = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private bool _hasSmart;
    [ObservableProperty] private bool _hasEvents;
    [ObservableProperty] private bool _smartCountersUnavailable;

    [ObservableProperty] private string _verdictSummary = string.Empty;
    [ObservableProperty] private VerdictStatus _verdictStatus = VerdictStatus.Unknown;

    // ---- Health Score ----
    [ObservableProperty] private string _healthScoreText = "—";
    [ObservableProperty] private string _healthLevelText = string.Empty;
    [ObservableProperty] private Brush _healthBrush = new SolidColorBrush(Color.FromRgb(0x8B, 0x95, 0xA7));
    [ObservableProperty] private bool _healthHasData;
    [ObservableProperty] private string _healthSaveStatus = string.Empty;

    // ---- Health history / trend ----
    [ObservableProperty] private bool _hasHealthHistory;
    [ObservableProperty] private string _healthHistoryEmptyText = string.Empty;
    [ObservableProperty] private List<ChartSeries> _healthTrendSeries = new();

    public string HealthTitleText => LocOr("dash_health_score", "Health Score");
    public string HealthBreakdownTitleText => LocOr("health_breakdown_title", "Разбивка по осям");
    public string HealthSaveButtonText => LocOr("health_save_btn", "Сохранить проверку");
    public string HealthHistoryTitleText => LocOr("health_history_title", "История проверок");
    public string HealthScaleHintText => LocOr("health_score_scale_hint", "из 100");

    private List<SmartInfo> _rawSmart = new();
    private List<VerdictItem> _rawVerdict = new();
    private HardwareInfo? _rawHw;
    private EventSummary? _rawEvents;
    private IReadOnlyList<SensorItem> _rawSensors = Array.Empty<SensorItem>();
    private bool _hasLoaded;
    private string? _statusKey;

    public DashboardViewModel(IHardwareCollector hardware, ISmartService smart, IEventLogService events, ISensorService sensors)
    {
        _hardware = hardware;
        _smart = smart;
        _events = events;
        _sensors = sensors;
        VerdictSummary = Loc.Instance[VerdictSummaryKey(VerdictStatus)];
        Loc.Instance.PropertyChanged += (_, _) => OnLanguageChanged();
        _ = RefreshAsync();
    }

    private static string VerdictSummaryKey(VerdictStatus status) => status switch
    {
        VerdictStatus.Critical => "verdict_overall_critical",
        VerdictStatus.Warning => "verdict_overall_warning",
        VerdictStatus.Ok => "verdict_overall_ok",
        _ => "verdict_overall_unknown"
    };

    private void SetStatusKey(string key)
    {
        _statusKey = key;
        Status = Loc.Instance[key];
    }

    private void OnLanguageChanged()
    {
        try { ApplyVerdict(); } catch { /* ignore */ }
        try { RebuildSmart(); } catch { /* ignore */ }
        if (_statusKey is not null)
        {
            try { Status = Loc.Instance[_statusKey]; } catch { /* ignore */ }
        }
        OnPropertyChanged(nameof(SmartHint));
        OnPropertyChanged(nameof(ShowRestartAsAdmin));
        try { UpdateWheaText(); } catch { /* ignore */ }
        try { ApplyHealthLocalization(); } catch { /* ignore */ }
    }

    private void ApplyHealthLocalization()
    {
        OnPropertyChanged(nameof(HealthTitleText));
        OnPropertyChanged(nameof(HealthBreakdownTitleText));
        OnPropertyChanged(nameof(HealthSaveButtonText));
        OnPropertyChanged(nameof(HealthHistoryTitleText));
        OnPropertyChanged(nameof(HealthScaleHintText));
        ApplyHealthUi();
    }

    private void UpdateWheaText()
    {
        string none = WheaErrors == 0 ? " (" + Loc.Instance["dash_events_whea_none"] + ")" : "";
        WheaErrorsText = Loc.Instance["dash_events_whea"] + ": " + WheaErrors + none;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        SetStatusKey("common_loading");

        try
        {
            var hw = await Task.Run(() =>
            {
                try { return _hardware.Collect(); }
                catch { return null; }
            });

            if (hw is not null) ApplyHardware(hw);
            else SetStatusKey("dash_load_failed");
            _rawHw = hw;

            var smart = await Task.Run(() =>
            {
                try { return _smart.Collect() ?? new List<SmartInfo>(); }
                catch { return new List<SmartInfo>(); }
            });

            _rawSmart = smart;
            RebuildSmart();

            var ev = await Task.Run(() =>
            {
                try { return _events.Collect(7); }
                catch { return null; }
            });

            TopProviders.Clear();
            EventGroups.Clear();
            EventItems.Clear();
            TotalErrors = ev?.TotalErrors ?? 0;
            TotalWarnings = ev?.TotalWarnings ?? 0;
            WheaErrors = ev?.WheaErrors ?? 0;
            if (ev?.TopProviders is not null)
                foreach (var p in ev.TopProviders) TopProviders.Add(p);
            if (ev?.Groups is not null)
                foreach (var g in ev.Groups) if (g is not null) EventGroups.Add(g);
            if (ev?.Items is not null)
                foreach (var i in ev.Items) EventItems.Add(i);
            UpdateWheaText();
            HasEvents = EventItems.Count > 0 || TopProviders.Count > 0 || EventGroups.Count > 0 || WheaErrors > 0;

            var sensors = await Task.Run(() =>
            {
                try
                {
                    _sensors.Open();
                    _sensors.Update();
                    return _sensors.GetAll() ?? (IReadOnlyList<SensorItem>)Array.Empty<SensorItem>();
                }
                catch
                {
                    return (IReadOnlyList<SensorItem>)Array.Empty<SensorItem>();
                }
            });

            var stress = AppState.SnapshotStress();
            var benchmarks = AppState.SnapshotBenchmarks();
            _rawEvents = ev;
            _rawSensors = sensors;

            List<VerdictItem> verdict;
            try
            {
                verdict = await Task.Run(() => _verdict.Evaluate(
                    hw ?? new HardwareInfo(),
                    smart,
                    ev ?? new EventSummary(),
                    stress,
                    benchmarks,
                    sensors));
            }
            catch
            {
                verdict = new List<VerdictItem>();
            }

            _rawVerdict = verdict;
            VerdictStatus = VerdictService.Aggregate(verdict);
            ApplyVerdict();
            ApplyHealth(sensors, smart);

            if (hw is not null)
            {
                _hasLoaded = true;
                SetStatusKey("common_ready");
            }
        }
        catch (Exception ex)
        {
            _statusKey = null;
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Lightweight refresh used when the Dashboard tab is revisited: re-evaluates the
    /// verdict/health from the already collected hardware, SMART and event data plus
    /// fresh stress/benchmark snapshots and the current sensor values. Avoids a full
    /// multi-second WMI reload (and the "Загрузка..." flicker) on every navigation.
    /// Falls back to a full refresh when nothing has been loaded yet or a load failed.
    /// </summary>
    public async Task RefreshOnVisitAsync()
    {
        if (!_hasLoaded)
        {
            await RefreshAsync();
            return;
        }
        if (IsBusy) return;

        try
        {
            var sensors = await Task.Run(() =>
            {
                try
                {
                    _sensors.Update();
                    return _sensors.GetAll() ?? _rawSensors;
                }
                catch { return _rawSensors; }
            });
            _rawSensors = sensors;

            var stress = AppState.SnapshotStress();
            var benchmarks = AppState.SnapshotBenchmarks();

            List<VerdictItem> verdict;
            try
            {
                verdict = await Task.Run(() => _verdict.Evaluate(
                    _rawHw ?? new HardwareInfo(),
                    _rawSmart,
                    _rawEvents ?? new EventSummary(),
                    stress,
                    benchmarks,
                    sensors));
            }
            catch
            {
                verdict = new List<VerdictItem>();
            }

            _rawVerdict = verdict;
            VerdictStatus = VerdictService.Aggregate(verdict);
            ApplyVerdict();
            ApplyHealth(sensors, _rawSmart);
            if (_statusKey != "common_ready") SetStatusKey("common_ready");
        }
        catch (Exception ex)
        {
            _statusKey = null;
            try { Status = ex.Message; } catch { }
        }
    }

    /// <summary>Текущий процесс запущен от администратора (UAC-повышен).</summary>
    public static bool IsAdministrator
    {
        get
        {
            try
            {
                using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                var principal = new System.Security.Principal.WindowsPrincipal(identity);
                return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    /// <summary>Текст подсказки под таблицей SMART (разный для админа и обычного запуска).</summary>
    public string SmartHint => IsAdministrator
        ? Loc.Instance["dash_smart_hint_admin"]
        : Loc.Instance["dash_smart_hint_user"];

    /// <summary>Кнопку «Перезапустить от администратора» показываем только если мы не админ.</summary>
    public bool ShowRestartAsAdmin => SmartCountersUnavailable && !IsAdministrator;

    private void RebuildSmart()
    {
        SmartItems.Clear();
        bool anyUnavailable = false;
        foreach (var s in _rawSmart)
        {
            if (s is null) continue;
            SmartItems.Add(SmartRow.From(s));
            if (SmartRow.CountersUnavailable(s)) anyUnavailable = true;
        }
        HasSmart = SmartItems.Count > 0;
        SmartCountersUnavailable = anyUnavailable;
        OnSmartAvailabilityChanged();
    }

    private void ApplyVerdict()
    {
        VerdictItems.Clear();
        foreach (var v in _rawVerdict)
        {
            if (v is null) continue;
            VerdictItems.Add(new VerdictItem
            {
                Area = Loc.Instance[AppLocalizer.VerdictAreaKey(v.Area)],
                Status = v.Status,
                Title = Loc.Instance[AppLocalizer.VerdictTitleKey(v.Title)],
                Detail = v.Detail
            });
        }
        VerdictSummary = Loc.Instance[VerdictSummaryKey(VerdictStatus)];
    }

    private void OnSmartAvailabilityChanged()
    {
        OnPropertyChanged(nameof(SmartHint));
        OnPropertyChanged(nameof(ShowRestartAsAdmin));
    }

    [RelayCommand]
    private void RestartAsAdmin()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas"
            });
            Application.Current?.Shutdown();
        }
        catch (Exception ex)
        {
            try { Status = ex.Message; } catch { }
        }
    }

    // ---------------------------------------------------------------- Health Score

    /// <summary>Maps the verdict areas to score axes (devices are optional — only when the verdict has them).</summary>
    private static HealthAxis? AxisOf(string? area)
    {
        if (area == VerdictService.AreaSmart) return HealthAxis.Smart;
        if (area == VerdictService.AreaStress) return HealthAxis.Stress;
        if (area == VerdictService.AreaSensors) return HealthAxis.Sensors;
        if (area == VerdictService.AreaEvents) return HealthAxis.Events;
        if (area == VerdictService.AreaBattery) return HealthAxis.Battery;
        if (area == VerdictService.AreaDevices) return HealthAxis.Devices;
        return null;
    }

    private static HealthSeverity SeverityOf(VerdictStatus status) => status switch
    {
        VerdictStatus.Ok => HealthSeverity.Ok,
        VerdictStatus.Warning => HealthSeverity.Warning,
        VerdictStatus.Critical => HealthSeverity.Critical,
        _ => HealthSeverity.Unknown
    };

    /// <summary>Called after every verdict refresh: computes the score, auto-saves it and updates the UI.</summary>
    private void ApplyHealth(IReadOnlyList<SensorItem>? sensors, List<SmartInfo>? smart)
    {
        HealthScoreResult result;
        try
        {
            var signals = new List<HealthSignal>();
            foreach (var v in _rawVerdict)
            {
                if (v is null) continue;
                var axis = AxisOf(v.Area);
                if (axis is null) continue;
                signals.Add(new HealthSignal
                {
                    Axis = axis.Value,
                    Severity = SeverityOf(v.Status),
                    Text = v.Title ?? string.Empty
                });
            }
            result = _healthScore.Compute(signals);
        }
        catch
        {
            result = new HealthScoreResult();
        }

        _healthResult = result;

        var (cpu, gpu) = AlertsService.ReadTemperatures(sensors);
        _snapCpuTemp = cpu;
        _snapGpuTemp = gpu;
        _snapDiskWear = MaxDiskWear(smart);
        _snapVerdictOverall = VerdictStatus.ToString();

        HealthSaveStatus = string.Empty;
        try { AutoSaveHealth(); } catch { /* history is best-effort */ }
        ApplyHealthUi();
    }

    private static int? MaxDiskWear(List<SmartInfo>? smart)
    {
        if (smart is null) return null;
        long max = 0;
        foreach (var s in smart)
        {
            if (s is null || s.Wear <= 0) continue;
            if (s.Wear > max) max = s.Wear;
        }
        return max > 0 ? (int)Math.Clamp(max, 0, 100) : null;
    }

    /// <summary>Сохранение снапшота после сформированного вердикта; одинаковые проверки в пределах минуты не дублируются.</summary>
    private void AutoSaveHealth()
    {
        var result = _healthResult;
        if (result is null || !result.HasData) return;

        var entry = BuildHistoryEntry(result);
        var existing = _healthHistory.Load();
        var last = existing.Count > 0 ? existing[existing.Count - 1] : null;
        if (last is not null
            && last.Score == entry.Score
            && string.Equals(last.VerdictOverall, entry.VerdictOverall, StringComparison.Ordinal)
            && SameBreakdown(last.Breakdown, entry.Breakdown)
            && entry.Timestamp >= last.Timestamp
            && (entry.Timestamp - last.Timestamp).TotalSeconds < AutoSaveCooldownSeconds)
            return;

        _healthHistory.Append(entry);
    }

    private static bool SameBreakdown(Dictionary<string, int>? a, Dictionary<string, int>? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.Count != b.Count) return false;
        foreach (var kv in a)
            if (!b.TryGetValue(kv.Key, out var v) || v != kv.Value) return false;
        return true;
    }

    private HealthHistoryEntry BuildHistoryEntry(HealthScoreResult result) =>
        HealthHistoryService.FromScore(result, _snapVerdictOverall, _snapCpuTemp, _snapGpuTemp, _snapDiskWear, DateTime.Now);

    /// <summary>Ручное сохранение текущей проверки в историю (кнопка в блоке Health Score).</summary>
    [RelayCommand]
    private void SaveHealthCheck()
    {
        try
        {
            if (_healthResult is null || !_healthResult.HasData)
            {
                HealthSaveStatus = LocOr("health_no_data", "Нет данных для сохранения.");
                return;
            }

            bool ok = _healthHistory.Append(BuildHistoryEntry(_healthResult));
            RebuildHealthTrend();
            HealthSaveStatus = ok
                ? string.Format(LocOr("health_saved", "Проверка сохранена: записей в истории — {0}"), _healthHistory.Load().Count)
                : LocOr("health_save_error", "Не удалось записать историю проверок.");
        }
        catch (Exception ex)
        {
            try { HealthSaveStatus = ex.Message; } catch { }
        }
    }

    private void ApplyHealthUi()
    {
        var result = _healthResult;
        if (result is null)
        {
            HealthHasData = false;
            HealthScoreText = "—";
            HealthLevelText = LocOr("verdict_overall_unknown", "Нет данных");
            HealthBrush = MakeBrush(HealthScoreService.ColorUnknown);
        }
        else
        {
            HealthHasData = result.HasData;
            HealthScoreText = result.HasData ? result.Score.ToString() : "—";
            HealthLevelText = result.HasData
                ? LevelText(result.Level)
                : LocOr("verdict_overall_unknown", "Нет данных");
            HealthBrush = MakeBrush(result.HasData ? result.Color : HealthScoreService.ColorUnknown);
        }

        HealthAxes.Clear();
        if (result is not null)
        {
            foreach (var a in result.Axes)
            {
                HealthAxes.Add(new HealthAxisRow
                {
                    Title = AxisText(a.Axis),
                    HasData = a.HasData,
                    Score = a.Score,
                    ScoreText = a.HasData ? a.Score.ToString() : "—",
                    BarWidth = a.HasData ? Math.Clamp(a.Score, 0, 100) * 1.6 : 0,
                    FillBrush = MakeBrush(a.HasData ? HealthScoreService.ColorForScore(a.Score) : HealthScoreService.ColorUnknown)
                });
            }
        }

        RebuildHealthTrend();
    }

    /// <summary>Строит серию тренда Health Score по файлу истории (через SimpleChart).</summary>
    private void RebuildHealthTrend()
    {
        List<HealthHistoryEntry> history;
        try { history = _healthHistory.Load(); } catch { history = new List<HealthHistoryEntry>(); }

        // Хронологический порядок: на графике время идёт слева направо.
        history = history.OrderBy(e => e.Timestamp).ToList();

        // SimpleChart рисует линию от двух точек — при 0/1 записи показываем заглушку.
        if (history.Count < 2)
        {
            HasHealthHistory = false;
            HealthTrendSeries = new List<ChartSeries>();
            HealthHistoryEmptyText = history.Count == 0
                ? LocOr("health_history_empty", "История пуста — сохраните проверку, чтобы увидеть тренд.")
                : LocOr("health_history_pending", "Сохранена одна проверка — тренд появится после следующей.");
            return;
        }

        HasHealthHistory = true;
        HealthHistoryEmptyText = string.Empty;
        HealthTrendSeries = new List<ChartSeries>
        {
            new ChartSeries
            {
                Name = LocOr("health_trend_series", "Health Score"),
                Color = Color.FromRgb(0x4F, 0x8C, 0xFF),
                Kind = SensorKind.Load, // fixed 0..100 scale, legend shows plain score (no "%")
                Values = history.Select(e => (double)Math.Clamp(e.Score, 0, 100)).ToList(),
                Times = history.Select(e => e.Timestamp).ToList()
            }
        };
    }

    private static string LevelText(HealthLevel level) => level switch
    {
        HealthLevel.Excellent => LocOr("health_level_excellent", "Отлично"),
        HealthLevel.Good => LocOr("health_level_good", "Хорошо"),
        HealthLevel.Fair => LocOr("health_level_fair", "Есть замечания"),
        _ => LocOr("health_level_poor", "Плохо")
    };

    private static string AxisText(HealthAxis axis) => axis switch
    {
        HealthAxis.Smart => LocOr("health_axis_smart", "SMART"),
        HealthAxis.Stress => LocOr("health_axis_stress", "Стресс-тесты"),
        HealthAxis.Sensors => LocOr("health_axis_sensors", "Датчики"),
        HealthAxis.Events => LocOr("health_axis_events", "Журнал событий"),
        HealthAxis.Battery => LocOr("health_axis_battery", "Батарея"),
        _ => LocOr("health_axis_devices", "Устройства")
    };

    private static string LocOr(string key, string fallback)
    {
        var value = Loc.Instance[key];
        return string.IsNullOrEmpty(value) || value == key ? fallback : value;
    }

    private static Brush MakeBrush(string hex)
    {
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
        catch
        {
            return Brushes.Gray;
        }
    }

    private void ApplyHardware(HardwareInfo hw)
    {
        Board = $"{hw.BoardManufacturer} {hw.BoardProduct}".Trim();
        Bios = $"{hw.BiosVersion} ({hw.BiosDate})".Trim();
        Cpu = $"{hw.CpuName} — {hw.CpuCores} C / {hw.CpuThreads} T";
        Ram = $"{hw.RamTotalGb:0.#} GB";
        RamModules = ToLines(hw.RamModules);
        Disks = hw.Disks ?? string.Empty;
        Gpus = ToLines(hw.Gpus);
        Os = $"{hw.OsCaption} (build {hw.OsBuild})".Trim();
        Host = hw.HostName ?? string.Empty;
    }

    /// <summary>One module / GPU per line: "a; b; c" becomes "a\nb\nc".</summary>
    private static string ToLines(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var parts = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? string.Empty : string.Join(Environment.NewLine, parts);
    }
}
