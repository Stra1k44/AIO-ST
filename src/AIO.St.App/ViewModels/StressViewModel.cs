using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.App.ViewModels;

public partial class KindOption : ObservableObject
{
    public StressKind Kind { get; }
    [ObservableProperty] private string _title;
    public KindOption(StressKind kind, string title) { Kind = kind; _title = title; }
    public override string ToString() => Title;
}

public partial class DurationOption : ObservableObject
{
    public int Minutes { get; }
    public bool IsCustom { get; }
    [ObservableProperty] private string _title;
    public DurationOption(int minutes, string title, bool isCustom = false)
    {
        Minutes = minutes;
        IsCustom = isCustom;
        _title = title;
    }
    public int TotalSeconds => Minutes * 60;
    public override string ToString() => Title;
}

public partial class ModeOption : ObservableObject
{
    public StressMode Mode { get; }
    [ObservableProperty] private string _title;
    public ModeOption(StressMode mode, string title) { Mode = mode; _title = title; }
    public override string ToString() => Title;
}

public partial class LoadOption : ObservableObject
{
    public StressLoadType LoadType { get; }
    [ObservableProperty] private string _title;
    public LoadOption(StressLoadType loadType, string title) { LoadType = loadType; _title = title; }
    public override string ToString() => Title;
}

public partial class ThreadModeOption : ObservableObject
{
    public StressThreadMode Mode { get; }
    [ObservableProperty] private string _title;
    public ThreadModeOption(StressThreadMode mode, string title) { Mode = mode; _title = title; }
    public override string ToString() => Title;
}

public partial class DataSetOption : ObservableObject
{
    public StressDataSet DataSet { get; }
    [ObservableProperty] private string _title;
    public DataSetOption(StressDataSet dataSet, string title) { DataSet = dataSet; _title = title; }
    public override string ToString() => Title;
}

/// <summary>JSON format of a stress profile: { name, kind, durationSec, maxTempC, maxGpuTempC, threads, stopOnFirstError, mode, loadType, threadMode, fixedThreads, startCycle, cycleSeconds, dataSet }.</summary>
public sealed class StressProfileData
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = "Cpu";
    [JsonPropertyName("durationSec")] public int DurationSec { get; set; } = 900;
    [JsonPropertyName("maxTempC")] public double MaxTempC { get; set; } = 90;
    [JsonPropertyName("maxGpuTempC")] public double MaxGpuTempC { get; set; }
    [JsonPropertyName("threads")] public int Threads { get; set; }
    [JsonPropertyName("stopOnFirstError")] public bool StopOnFirstError { get; set; }
    [JsonPropertyName("mode")] public string Mode { get; set; } = "Normal";
    [JsonPropertyName("loadType")] public string LoadType { get; set; } = "Steady";
    [JsonPropertyName("threadMode")] public string ThreadMode { get; set; } = "Auto";
    [JsonPropertyName("fixedThreads")] public int FixedThreads { get; set; }
    [JsonPropertyName("startCycle")] public int StartCycle { get; set; }
    [JsonPropertyName("cycleSeconds")] public int CycleSeconds { get; set; } = 60;
    [JsonPropertyName("dataSet")] public string DataSet { get; set; } = "Large";
}

public partial class ProfileOption : ObservableObject
{
    public string Name { get; }
    public bool IsBuiltIn { get; }
    public StressProfileData? Data { get; }
    [ObservableProperty] private string _title;
    public ProfileOption(string name, string title, bool isBuiltIn, StressProfileData? data)
    {
        Name = name;
        _title = title;
        IsBuiltIn = isBuiltIn;
        Data = data;
    }
    public override string ToString() => Title;
}

public partial class ScenarioOption : ObservableObject
{
    public string Name { get; }
    public bool IsBuiltIn { get; }
    public Scenario Data { get; }
    [ObservableProperty] private string _title;
    public ScenarioOption(string name, string title, bool isBuiltIn, Scenario data)
    {
        Name = name;
        _title = title;
        IsBuiltIn = isBuiltIn;
        Data = data;
    }
    public override string ToString() => Title;
}

public partial class ScenarioStepOption : ObservableObject
{
    public int Index { get; }
    public ScenarioStep Step { get; }
    [ObservableProperty] private string _title;
    public ScenarioStepOption(int index, ScenarioStep step, string title)
    {
        Index = index;
        Step = step;
        _title = title;
    }
    public override string ToString() => Title;
}

public partial class ChartSeriesOption : ObservableObject
{
    public string Key { get; }
    [ObservableProperty] private string _title;
    [ObservableProperty] private bool _isChecked;
    public ChartSeriesOption(string key, string title, bool isChecked = false) { Key = key; _title = title; _isChecked = isChecked; }
    public override string ToString() => Title;
}

public partial class StressViewModel : ObservableObject
{
    private readonly StressTestRunner _runner;
    private readonly ISensorService? _sensors;
    private CancellationTokenSource? _cts;
    private readonly DispatcherTimer _liveTimer;
    private int _liveIntervalMs;
    private bool _liveBusy;
    private StressResult? _lastResult;
    private readonly StressAlertService _throttleAlerts = new();

    private const int MaxPoints = 120;
    private readonly List<double> _tempCpu = new();
    private readonly List<double> _tempGpu = new();
    private readonly List<double> _loadCpu = new();
    private readonly List<double> _loadGpu = new();
    private readonly List<double> _clockCpu = new();
    private readonly List<double> _clockGpu = new();
    private readonly List<double> _ram = new();
    private readonly List<double> _net = new();

    public ObservableCollection<KindOption> Kinds { get; } = new();
    public ObservableCollection<ModeOption> Modes { get; } = new();
    public ObservableCollection<LoadOption> LoadTypes { get; } = new();
    public ObservableCollection<ThreadModeOption> ThreadModes { get; } = new();
    public ObservableCollection<DataSetOption> DataSets { get; } = new();
    public ObservableCollection<DurationOption> Durations { get; } = new();
    public ObservableCollection<ProfileOption> Profiles { get; } = new();
    public ObservableCollection<ScenarioOption> Scenarios { get; } = new();
    public ObservableCollection<ScenarioStepOption> ScenarioSteps { get; } = new();
    public ObservableCollection<ChartSeriesOption> SeriesOptions { get; } = new();
    public ObservableCollection<string> Logs { get; } = new();

    [ObservableProperty] private KindOption? _selectedKind;
    [ObservableProperty] private ModeOption? _selectedMode;
    [ObservableProperty] private LoadOption? _selectedLoadType;
    [ObservableProperty] private ThreadModeOption? _selectedThreadMode;
    [ObservableProperty] private DataSetOption? _selectedDataSet;
    [ObservableProperty] private string _fixedThreadsText = "0";
    [ObservableProperty] private string _cycleStartText = "0";
    [ObservableProperty] private string _cycleSecondsText = "60";
    [ObservableProperty] private DurationOption? _selectedDuration;
    [ObservableProperty] private ProfileOption? _selectedProfile;
    [ObservableProperty] private ScenarioOption? _selectedScenario;
    [ObservableProperty] private string _maxTempText = "90";
    [ObservableProperty] private string _maxGpuTempText = "0";
    [ObservableProperty] private bool _stopOnFirstError;
    [ObservableProperty] private string _profileName = string.Empty;
    [ObservableProperty] private bool _isCustomDuration;
    [ObservableProperty] private string _customMinutesText = "1";
    [ObservableProperty] private string _customSecondsText = "0";

    private int _threads;
    private bool _suppressProfileApply;
    private bool _suppressScenarioApply;
    private Scenario _draftScenario = new();
    private double _runTotalSeconds = 900;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunScenarioCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    private bool _isRunning;

    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _status = string.Empty;

    [ObservableProperty] private string _curTemp = "—";
    [ObservableProperty] private string _curLoad = "—";
    [ObservableProperty] private string _curClock = "—";
    [ObservableProperty] private string _curPower = "—";
    [ObservableProperty] private string _curRam = "—";
    [ObservableProperty] private string _curGpuTemp = "—";
    [ObservableProperty] private string _curGpuLoad = "—";
    [ObservableProperty] private string _curThroughput = "—";
    [ObservableProperty] private string _curVolt12 = "—";
    [ObservableProperty] private string _curVolt5 = "—";
    [ObservableProperty] private string _curVolt33 = "—";
    [ObservableProperty] private string _curVcore = "—";
    [ObservableProperty] private string _curFanCpu = "—";
    [ObservableProperty] private string _curFanGpu = "—";
    [ObservableProperty] private string _curGpuPower = "—";
    [ObservableProperty] private string _curGpuClock = "—";

    // ---- Summary of the last finished test ----
    [ObservableProperty] private bool _hasSummary;
    [ObservableProperty] private string _summaryText = string.Empty;
    [ObservableProperty] private string _summaryTemp = "—";
    [ObservableProperty] private string _summaryLoad = "—";
    [ObservableProperty] private string _summaryClock = "—";
    [ObservableProperty] private string _summaryThroughput = "—";
    [ObservableProperty] private string _summaryErrors = "—";
    [ObservableProperty] private string _summaryTempStop = "—";
    [ObservableProperty] private string _verdictText = string.Empty;
    [ObservableProperty] private string _verdictBrush = "#3FB950";

    /// <summary>Number of throttling events detected in the current run (0 = indicator hidden).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThrottling))]
    private int _throttlingCount;

    /// <summary>Localized badge text «Троттлинг: N».</summary>
    [ObservableProperty] private string _throttlingBadgeText = string.Empty;

    public bool IsThrottling => ThrottlingCount > 0;

    /// <summary>Max CPU temperature + Data set are relevant for the CPU family.</summary>
    public bool ShowCpuOptions => StressViewOptions.ShowCpuOptions(SelectedKind?.Kind ?? StressKind.Cpu);
    /// <summary>Max GPU temperature is relevant for the GPU family.</summary>
    public bool ShowGpuOptions => StressViewOptions.ShowGpuOptions(SelectedKind?.Kind ?? StressKind.Cpu);
    /// <summary>Thread / cycle expander is relevant for the CPU family only.</summary>
    public bool ShowThreadOptions => StressViewOptions.ShowThreadOptions(SelectedKind?.Kind ?? StressKind.Cpu);

    partial void OnThrottlingCountChanged(int value) => RefreshThrottlingBadge();

    private void RefreshThrottlingBadge()
    {
        try
        {
            ThrottlingBadgeText = string.Format(
                CultureInfo.CurrentCulture,
                LocOr("stress_throttling_badge", "Троттлинг: {0}"),
                ThrottlingCount);
        }
        catch
        {
            ThrottlingBadgeText = $"Троттлинг: {ThrottlingCount}";
        }
    }

    public event Action? ChartUpdated;

    public IReadOnlyList<double> TempCpuPoints => _tempCpu;
    public IReadOnlyList<double> TempGpuPoints => _tempGpu;
    public IReadOnlyList<double> LoadCpuPoints => _loadCpu;
    public IReadOnlyList<double> LoadGpuPoints => _loadGpu;
    public IReadOnlyList<double> ClockCpuPoints => _clockCpu;
    public IReadOnlyList<double> ClockGpuPoints => _clockGpu;
    public IReadOnlyList<double> RamPoints => _ram;
    public IReadOnlyList<double> NetPoints => _net;

    public StressViewModel(StressTestRunner runner, ISensorService? sensors)
    {
        _runner = runner;
        _sensors = sensors;
        SetStatusKey("stress_idle");
        BuildOptions();

        _liveIntervalMs = ReadPollInterval();
        _liveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(_liveIntervalMs)
        };
        _liveTimer.Tick += OnLiveTick;
        _liveTimer.Start();
        _ = LiveTickAsync();

        Loc.Instance.PropertyChanged += (_, _) =>
        {
            BuildOptions();
            if (_statusKey is not null) Status = Loc.Instance[_statusKey];
            RefreshThrottlingBadge();
        };

        RefreshThrottlingBadge();
    }

    private string? _statusKey;

    private void SetStatusKey(string key)
    {
        _statusKey = key;
        Status = Loc.Instance[key];
    }

    private static int ReadPollInterval()
    {
        try { return Math.Clamp(AppSettings.PollIntervalMs, 250, 10000); }
        catch { return 1000; }
    }

    private void OnLiveTick(object? sender, EventArgs e)
    {
        try
        {
            var desired = ReadPollInterval();
            if (desired != _liveIntervalMs)
            {
                _liveIntervalMs = desired;
                _liveTimer.Interval = TimeSpan.FromMilliseconds(desired);
            }
        }
        catch { }
        _ = LiveTickAsync();
    }

    private async Task LiveTickAsync()
    {
        if (_liveBusy || IsRunning || _sensors is null) return;
        _liveBusy = true;
        try
        {
            SensorReading? reading = null;
            try
            {
                reading = await Task.Run(() =>
                {
                    try
                    {
                        _sensors.Update();
                        return SensorReading.From(_sensors.GetAll());
                    }
                    catch { return null; }
                });
            }
            catch { reading = null; }

            if (reading is null || IsRunning) return;
            ApplyReading(reading);
        }
        finally
        {
            _liveBusy = false;
        }
    }

    private void ApplyReading(SensorReading r)
    {
        CurTemp = Fmt(r.CpuTemp, "0.0", "°C");
        CurLoad = Fmt(r.CpuLoad, "0", "%");
        CurClock = Fmt(r.CpuClock, "0", "MHz");
        CurPower = Fmt(r.CpuPower, "0.0", "W");
        CurGpuTemp = Fmt(r.GpuTemp, "0.0", "°C");
        CurGpuLoad = Fmt(r.GpuLoad, "0", "%");
        CurRam = Fmt(r.RamPct ?? ReadMemoryLoadPct(), "0", "%");
        CurGpuPower = Fmt(r.GpuPower, "0.0", "W");
        CurGpuClock = Fmt(r.GpuClock, "0", "MHz");
        CurVolt12 = Fmt(r.Volt12, "0.00", "V");
        CurVolt5 = Fmt(r.Volt5, "0.00", "V");
        CurVolt33 = Fmt(r.Volt33, "0.00", "V");
        CurVcore = Fmt(r.Vcore, "0.000", "V");
        CurFanCpu = Fmt(r.FanCpu, "0", "RPM");
        CurFanGpu = Fmt(r.FanGpu, "0", "RPM");

        if (r.CpuTemp.HasValue) AddPoint(_tempCpu, r.CpuTemp.Value);
        if (r.CpuLoad.HasValue) AddPoint(_loadCpu, r.CpuLoad.Value);
        if (r.GpuTemp.HasValue) AddPoint(_tempGpu, r.GpuTemp.Value);
        if (r.GpuLoad.HasValue) AddPoint(_loadGpu, r.GpuLoad.Value);
        if (r.CpuClock.HasValue) AddPoint(_clockCpu, r.CpuClock.Value);
        if (r.GpuClock.HasValue) AddPoint(_clockGpu, r.GpuClock.Value);
        if (r.RamPct.HasValue) AddPoint(_ram, r.RamPct.Value);
        if (r.NetPct.HasValue) AddPoint(_net, r.NetPct.Value);

        ChartUpdated?.Invoke();
    }

    private static string Fmt(double? value, string format, string unit)
    {
        if (!value.HasValue) return "—";
        double v = value.Value;
        if (double.IsNaN(v) || double.IsInfinity(v)) return "—";
        return $"{v.ToString(format, CultureInfo.CurrentCulture)} {unit}";
    }

    private void BuildOptions()
    {
        var prevKind = SelectedKind?.Kind ?? StressKind.Cpu;
        var prevMode = SelectedMode?.Mode ?? StressMode.Normal;
        var prevLoad = SelectedLoadType?.LoadType ?? StressLoadType.Steady;
        var prevThreadMode = SelectedThreadMode?.Mode ?? StressThreadMode.Auto;
        var prevDataSet = SelectedDataSet?.DataSet ?? StressDataSet.Large;
        var prevCustom = SelectedDuration?.IsCustom == true;
        var prevDuration = SelectedDuration?.Minutes ?? 15;
        var prevProfileNameText = ProfileName;
        var prevProfileTitle = SelectedProfile?.Title;

        Kinds.Clear();
        IReadOnlyList<StressKind> supported;
        try { supported = StressTestRunner.SupportedKinds; }
        catch { supported = new[] { StressKind.Cpu }; }

        foreach (var k in supported)
        {
            var key = "kind_" + k.ToString().ToLowerInvariant();
            Kinds.Add(new KindOption(k, Loc.Instance[key]));
        }
        SelectedKind = Kinds.FirstOrDefault(x => x.Kind == prevKind) ?? Kinds.FirstOrDefault();

        Modes.Clear();
        Modes.Add(new ModeOption(StressMode.Normal, Loc.Instance["stress_mode_normal"]));
        Modes.Add(new ModeOption(StressMode.Extreme, Loc.Instance["stress_mode_extreme"]));
        SelectedMode = Modes.FirstOrDefault(x => x.Mode == prevMode) ?? Modes.FirstOrDefault();

        LoadTypes.Clear();
        LoadTypes.Add(new LoadOption(StressLoadType.Steady, Loc.Instance["stress_load_steady"]));
        LoadTypes.Add(new LoadOption(StressLoadType.Variable, Loc.Instance["stress_load_variable"]));
        SelectedLoadType = LoadTypes.FirstOrDefault(x => x.LoadType == prevLoad) ?? LoadTypes.FirstOrDefault();

        ThreadModes.Clear();
        ThreadModes.Add(new ThreadModeOption(StressThreadMode.Auto, Loc.Instance["stress_thread_auto"]));
        ThreadModes.Add(new ThreadModeOption(StressThreadMode.Fixed, Loc.Instance["stress_thread_fixed"]));
        ThreadModes.Add(new ThreadModeOption(StressThreadMode.CoreCycling, Loc.Instance["stress_thread_cycle"]));
        SelectedThreadMode = ThreadModes.FirstOrDefault(x => x.Mode == prevThreadMode) ?? ThreadModes.FirstOrDefault();

        DataSets.Clear();
        DataSets.Add(new DataSetOption(StressDataSet.Small, Loc.Instance["stress_dataset_small"]));
        DataSets.Add(new DataSetOption(StressDataSet.Medium, Loc.Instance["stress_dataset_medium"]));
        DataSets.Add(new DataSetOption(StressDataSet.Large, Loc.Instance["stress_dataset_large"]));
        SelectedDataSet = DataSets.FirstOrDefault(x => x.DataSet == prevDataSet) ?? DataSets.FirstOrDefault();

        Durations.Clear();
        foreach (var m in new[] { 15, 30, 60, 120 })
            Durations.Add(new DurationOption(m, $"{m} {Loc.Instance["stress_minutes"]}"));
        Durations.Add(new DurationOption(0, Loc.Instance["stress_custom_duration"], true));
        SelectedDuration = prevCustom
            ? Durations.FirstOrDefault(x => x.IsCustom) ?? Durations.FirstOrDefault()
            : Durations.FirstOrDefault(x => !x.IsCustom && x.Minutes == prevDuration) ?? Durations.FirstOrDefault();

        BuildProfiles();
        BuildScenarios();
        // Built-in profile titles are localized: keep the profile name box in sync with the UI language.
        if (SelectedProfile is { IsBuiltIn: true }
            && string.Equals(prevProfileNameText, prevProfileTitle, StringComparison.Ordinal))
        {
            ProfileName = SelectedProfile.Title;
        }

        BuildSeriesOptions();

        if (_lastResult is not null) ApplySummary(_lastResult);
    }

    partial void OnSelectedDurationChanged(DurationOption? value)
    {
        IsCustomDuration = value?.IsCustom == true;
    }

    private static readonly (string Key, string TitleKey)[] SeriesDefs =
    {
        ("cpu_temp", "stress_series_cpu_temp"),
        ("cpu_load", "stress_series_cpu_load"),
        ("cpu_clock", "stress_series_cpu_clock"),
        ("gpu_temp", "stress_series_gpu_temp"),
        ("gpu_load", "stress_series_gpu_load"),
        ("gpu_clock", "stress_series_gpu_clock"),
        ("ram", "stress_series_ram"),
        ("net", "stress_series_net"),
    };

    private static string[] DefaultSeriesFor(StressKind k) => k switch
    {
        StressKind.Memory => new[] { "ram" },
        StressKind.Gpu or StressKind.Vram => new[] { "gpu_temp", "gpu_load" },
        StressKind.Disk => new[] { "cpu_load" },
        StressKind.Network => new[] { "net" },
        StressKind.Power => new[] { "cpu_load", "gpu_load" },
        _ => new[] { "cpu_temp", "cpu_load" },
    };

    partial void OnSelectedKindChanged(KindOption? value)
    {
        OnPropertyChanged(nameof(ShowCpuOptions));
        OnPropertyChanged(nameof(ShowGpuOptions));
        OnPropertyChanged(nameof(ShowThreadOptions));
        if (SeriesOptions.Count == 0 || value is null) return;
        var def = DefaultSeriesFor(value.Kind);
        foreach (var o in SeriesOptions)
        {
            bool want = def.Contains(o.Key);
            if (o.IsChecked != want) o.IsChecked = want;
        }
    }

    private void OnSeriesOptionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChartSeriesOption.IsChecked)) ChartUpdated?.Invoke();
    }

    private void BuildSeriesOptions()
    {
        var prev = SeriesOptions.Where(x => x.IsChecked).Select(x => x.Key).ToHashSet();
        bool had = SeriesOptions.Count > 0;
        var def = SelectedKind is null ? new[] { "cpu_temp", "cpu_load" } : DefaultSeriesFor(SelectedKind.Kind);
        SeriesOptions.Clear();
        foreach (var (key, titleKey) in SeriesDefs)
        {
            bool on = had ? prev.Contains(key) : def.Contains(key);
            var opt = new ChartSeriesOption(key, Loc.Instance[titleKey], on);
            opt.PropertyChanged += OnSeriesOptionPropertyChanged;
            SeriesOptions.Add(opt);
        }
    }

    // ------------------------------------------------------------------ profiles

    private static readonly JsonSerializerOptions ProfileJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static string ProfilesDir => AppPaths.ProfilesDir;

    private static string SafeFileName(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0) return string.Empty;
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
            sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        var result = sb.ToString().Trim().TrimEnd('.');
        if (result.Length > 64) result = result[..64].Trim();
        return result;
    }

    private void BuildProfiles(string? selectName = null)
    {
        var prevName = selectName ?? SelectedProfile?.Name;
        var autoSelect = false;
        _suppressProfileApply = true;
        try
        {
            Profiles.Clear();
            AddBuiltinProfile("quick", "Cpu", 300, 90, 0);
            AddBuiltinProfile("full", "CpuRam", 1800, 90, 0);
            AddBuiltinProfile("stability", "CpuRam", 3600, 90, 0);
            AddBuiltinProfile("network", "Network", 600, 0, 0);
            AddBuiltinProfile("gpu", "Gpu", 900, 85, 0);
            foreach (var p in LoadSavedProfiles())
                Profiles.Add(new ProfileOption(p.Name, p.Name, false, p));

            if (!string.IsNullOrEmpty(prevName))
                SelectedProfile = Profiles.FirstOrDefault(x => string.Equals(x.Name, prevName, StringComparison.OrdinalIgnoreCase));
            if (SelectedProfile is null)
            {
                SelectedProfile = Profiles.FirstOrDefault();
                autoSelect = true;
            }
        }
        finally
        {
            _suppressProfileApply = false;
        }

        if (autoSelect && SelectedProfile?.Data is not null)
            ApplyProfile(SelectedProfile.Data, SelectedProfile.Title);
    }

    private void AddBuiltinProfile(string id, string kind, int durationSec, double maxTempC, double maxGpuTempC)
    {
        var key = "profile_" + id;
        var title = Loc.Instance[key];
        var data = new StressProfileData
        {
            Name = title,
            Kind = kind,
            DurationSec = durationSec,
            MaxTempC = maxTempC,
            MaxGpuTempC = maxGpuTempC,
            Threads = 0,
            StopOnFirstError = false
        };
        Profiles.Add(new ProfileOption("builtin:" + id, title, true, data));
    }

    private static List<StressProfileData> LoadSavedProfiles()
    {
        var list = new List<StressProfileData>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var dir = ProfilesDir;
            if (!Directory.Exists(dir)) return list;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                try
                {
                    var data = JsonSerializer.Deserialize<StressProfileData>(File.ReadAllText(file), ProfileJsonOptions);
                    if (data is null) continue;
                    if (string.IsNullOrWhiteSpace(data.Name)) data.Name = Path.GetFileNameWithoutExtension(file);
                    data.Name = data.Name.Trim();
                    if (string.IsNullOrWhiteSpace(data.Kind)) data.Kind = "Cpu";
                    if (data.DurationSec < 1) data.DurationSec = 900;
                    if (!seen.Add(data.Name)) continue;
                    list.Add(data);
                }
                catch { /* skip malformed profile */ }
            }
        }
        catch { /* ignore: no profiles dir */ }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    partial void OnSelectedProfileChanged(ProfileOption? value)
    {
        if (_suppressProfileApply || value?.Data is null) return;
        ApplyProfile(value.Data, value.Title);
    }

    private void ApplyProfile(StressProfileData p, string displayName)
    {
        try
        {
            if (Enum.TryParse<StressKind>(p.Kind, ignoreCase: true, out var kind)
                && Enum.IsDefined(typeof(StressKind), kind))
            {
                var opt = Kinds.FirstOrDefault(k => k.Kind == kind);
                if (opt is not null) SelectedKind = opt;
                else Status = string.Format(Loc.Instance["stress_profile_unknown_kind"], p.Kind);
            }
            else
            {
                Status = string.Format(Loc.Instance["stress_profile_unknown_kind"], p.Kind);
            }

            if (Enum.TryParse<StressMode>(p.Mode, ignoreCase: true, out var mode))
            {
                var mOpt = Modes.FirstOrDefault(m => m.Mode == mode);
                if (mOpt is not null) SelectedMode = mOpt;
            }
            if (Enum.TryParse<StressLoadType>(p.LoadType, ignoreCase: true, out var lt))
            {
                var lOpt = LoadTypes.FirstOrDefault(l => l.LoadType == lt);
                if (lOpt is not null) SelectedLoadType = lOpt;
            }
            if (Enum.TryParse<StressThreadMode>(p.ThreadMode, ignoreCase: true, out var tm))
            {
                var tOpt = ThreadModes.FirstOrDefault(t => t.Mode == tm);
                if (tOpt is not null) SelectedThreadMode = tOpt;
            }
            if (Enum.TryParse<StressDataSet>(p.DataSet, ignoreCase: true, out var ds))
            {
                var dOpt = DataSets.FirstOrDefault(d => d.DataSet == ds);
                if (dOpt is not null) SelectedDataSet = dOpt;
            }
            if (p.FixedThreads > 0) FixedThreadsText = p.FixedThreads.ToString(CultureInfo.InvariantCulture);
            if (p.StartCycle >= 0) CycleStartText = p.StartCycle.ToString(CultureInfo.InvariantCulture);
            if (p.CycleSeconds > 0) CycleSecondsText = p.CycleSeconds.ToString(CultureInfo.InvariantCulture);

            int sec = Math.Clamp(p.DurationSec, 1, 86400);
            var preset = Durations.FirstOrDefault(d => !d.IsCustom && d.TotalSeconds == sec);
            if (preset is not null)
            {
                SelectedDuration = preset;
            }
            else
            {
                CustomMinutesText = (sec / 60).ToString(CultureInfo.InvariantCulture);
                CustomSecondsText = (sec % 60).ToString(CultureInfo.InvariantCulture);
                var custom = Durations.FirstOrDefault(d => d.IsCustom);
                if (custom is not null) SelectedDuration = custom;
            }

            MaxTempText = p.MaxTempC.ToString("0.##", CultureInfo.InvariantCulture);
            MaxGpuTempText = p.MaxGpuTempC.ToString("0.##", CultureInfo.InvariantCulture);
            StopOnFirstError = p.StopOnFirstError;
            _threads = p.Threads < 0 ? 0 : p.Threads;
            ProfileName = displayName;
        }
        catch { /* ignore broken profile fields */ }
    }

    private bool TryResolveDurationSeconds(out int seconds)
    {
        seconds = 0;
        if (SelectedDuration is { IsCustom: false })
        {
            seconds = SelectedDuration.TotalSeconds;
            return seconds is >= 1 and <= 86400;
        }

        var minText = (CustomMinutesText ?? string.Empty).Trim();
        var secText = (CustomSecondsText ?? string.Empty).Trim();
        int min = 0, sec = 0;
        if (minText.Length > 0 && !int.TryParse(minText, NumberStyles.Integer, CultureInfo.InvariantCulture, out min)) return false;
        if (secText.Length > 0 && !int.TryParse(secText, NumberStyles.Integer, CultureInfo.InvariantCulture, out sec)) return false;
        if (min < 0 || sec < 0) return false;
        long total = (long)min * 60 + sec;
        if (total < 1 || total > 86400) return false;
        seconds = (int)total;
        return true;
    }

    private static string FormatDuration(int seconds)
    {
        int m = seconds / 60;
        int s = seconds % 60;
        if (s == 0) return $"{m} {Loc.Instance["stress_minutes"]}";
        if (m == 0) return string.Format(Loc.Instance["stress_sec_fmt"], s);
        return string.Format(Loc.Instance["stress_min_sec_fmt"], m, s);
    }

    private static bool TryParseLimit(string? text, out double value, bool allowEmpty)
    {
        value = 0;
        var raw = (text ?? string.Empty).Trim().Replace(',', '.');
        if (raw.Length == 0) return allowEmpty;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0) return false;
        return true;
    }

    [RelayCommand]
    private void SaveProfile()
    {
        try
        {
            var name = (ProfileName ?? string.Empty).Trim();
            var safe = SafeFileName(name);
            if (name.Length == 0 || safe.Length == 0)
            {
                Status = Loc.Instance["stress_profile_name_required"];
                return;
            }
            if (!TryResolveDurationSeconds(out var sec))
            {
                Status = Loc.Instance["stress_bad_duration"];
                return;
            }
            if (!TryParseLimit(MaxTempText, out var maxTemp, allowEmpty: false))
            {
                Status = Loc.Instance["stress_no_temp"];
                return;
            }
            if (!TryParseLimit(MaxGpuTempText, out var maxGpu, allowEmpty: true))
            {
                Status = Loc.Instance["stress_bad_gpu_temp"];
                return;
            }

            var data = new StressProfileData
            {
                Name = name,
                Kind = (SelectedKind?.Kind ?? StressKind.Cpu).ToString(),
                DurationSec = sec,
                MaxTempC = maxTemp,
                MaxGpuTempC = maxGpu,
                Threads = _threads,
                StopOnFirstError = StopOnFirstError,
                Mode = (SelectedMode?.Mode ?? StressMode.Normal).ToString(),
                LoadType = (SelectedLoadType?.LoadType ?? StressLoadType.Steady).ToString(),
                ThreadMode = (SelectedThreadMode?.Mode ?? StressThreadMode.Auto).ToString(),
                FixedThreads = int.TryParse(FixedThreadsText, out var ft) && ft > 0 ? ft : 0,
                StartCycle = int.TryParse(CycleStartText, out var sc) && sc >= 0 ? sc : 0,
                CycleSeconds = int.TryParse(CycleSecondsText, out var cs) && cs > 0 ? cs : 60,
                DataSet = (SelectedDataSet?.DataSet ?? StressDataSet.Large).ToString()
            };

            var dir = ProfilesDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, safe + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(data, ProfileJsonOptions), new UTF8Encoding(false));

            var current = name;
            BuildProfiles(current);
            if (SelectedProfile is null)
            {
                _suppressProfileApply = true;
                SelectedProfile = Profiles.FirstOrDefault(x => !x.IsBuiltIn && string.Equals(x.Name, current, StringComparison.OrdinalIgnoreCase));
                _suppressProfileApply = false;
            }
            Status = string.Format(Loc.Instance["stress_profile_saved"], name);
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["stress_profile_error"], ex.Message);
        }
    }

    [RelayCommand]
    private void DeleteProfile()
    {
        try
        {
            var sel = SelectedProfile;
            if (sel is null) return;
            if (sel.IsBuiltIn)
            {
                Status = Loc.Instance["stress_profile_builtin_no_delete"];
                return;
            }

            var dir = ProfilesDir;
            var path = Path.Combine(dir, SafeFileName(sel.Name) + ".json");
            if (!File.Exists(path))
            {
                Status = string.Format(Loc.Instance["stress_profile_error"], sel.Name);
                return;
            }

            var deleted = sel.Name;
            File.Delete(path);
            BuildProfiles(string.Empty);
            if (SelectedProfile is null)
            {
                _suppressProfileApply = true;
                SelectedProfile = Profiles.FirstOrDefault();
                _suppressProfileApply = false;
            }
            Status = string.Format(Loc.Instance["stress_profile_deleted"], deleted);
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["stress_profile_error"], ex.Message);
        }
    }

    // ------------------------------------------------------------------ scenarios (playlists)

    private static string ScenariosDir => AppPaths.ScenariosDir;

    private static string LocOr(string key, string fallback)
    {
        string value = Loc.Instance[key];
        return value == key ? fallback : value;
    }

    private static string KindLabel(string kind)
    {
        if (StressKindParser.TryParse(kind, out var k))
        {
            string key = "kind_" + k.ToString().ToLowerInvariant();
            return LocOr(key, k.ToString());
        }
        return kind;
    }

    private static string DescribeScenarioStep(int index, ScenarioStep step)
    {
        string fmt = LocOr("stress_scenario_step_fmt", "{0}. {1} — {2} с ({3})");
        return string.Format(fmt, index + 1, KindLabel(step.Kind), step.DurationSec, step.LoadType);
    }

    private void BuildScenarios(string? selectName = null)
    {
        var prevName = selectName ?? SelectedScenario?.Name;
        bool autoSelect = false;
        bool hadSelection = SelectedScenario is not null;
        _suppressScenarioApply = true;
        try
        {
            Scenarios.Clear();
            var builtinNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var preset in ScenarioPresets.BuiltIn)
            {
                string key = ScenarioPresets.PresetKey(preset.Name);
                string locTitle = Loc.Instance[key];
                string title = locTitle == key ? preset.Name : locTitle;
                builtinNames.Add(preset.Name);
                Scenarios.Add(new ScenarioOption(preset.Name, title, true, preset));
            }
            foreach (var saved in ScenarioStore.LoadAll(ScenariosDir))
            {
                if (builtinNames.Contains(saved.Name)) continue;
                Scenarios.Add(new ScenarioOption(saved.Name, saved.Name, false, saved));
            }

            if (!string.IsNullOrEmpty(prevName))
                SelectedScenario = Scenarios.FirstOrDefault(x => string.Equals(x.Name, prevName, StringComparison.OrdinalIgnoreCase));
            if (SelectedScenario is null)
            {
                SelectedScenario = Scenarios.FirstOrDefault();
                autoSelect = true;
            }
        }
        finally
        {
            _suppressScenarioApply = false;
        }

        if (!hadSelection || autoSelect)
        {
            if (SelectedScenario?.Data is not null)
                ApplyScenario(SelectedScenario.Data);
        }
    }

    partial void OnSelectedScenarioChanged(ScenarioOption? value)
    {
        if (_suppressScenarioApply || value?.Data is null) return;
        ApplyScenario(value.Data);
    }

    private void ApplyScenario(Scenario data)
    {
        try
        {
            _draftScenario = data.Clone();
            if (string.IsNullOrWhiteSpace(_draftScenario.Name)) _draftScenario.Name = data.Name;
            RefreshScenarioSteps();
        }
        catch { /* ignore broken scenario */ }
    }

    private void RefreshScenarioSteps()
    {
        ScenarioSteps.Clear();
        for (int i = 0; i < _draftScenario.Steps.Count; i++)
        {
            var step = _draftScenario.Steps[i];
            ScenarioSteps.Add(new ScenarioStepOption(i, step, DescribeScenarioStep(i, step)));
        }
    }

    [RelayCommand]
    private void AddScenarioStep()
    {
        try
        {
            if (!TryResolveDurationSeconds(out var sec))
            {
                Status = Loc.Instance["stress_bad_duration"];
                return;
            }
            var step = new ScenarioStep
            {
                Kind = (SelectedKind?.Kind ?? StressKind.Cpu).ToString(),
                Mode = (SelectedMode?.Mode ?? StressMode.Normal).ToString(),
                LoadType = (SelectedLoadType?.LoadType ?? StressLoadType.Steady).ToString(),
                ThreadMode = (SelectedThreadMode?.Mode ?? StressThreadMode.Auto).ToString(),
                FixedThreads = int.TryParse(FixedThreadsText, out var ft) && ft > 0 ? ft : 0,
                StartCycle = int.TryParse(CycleStartText, out var sc) && sc >= 0 ? sc : 0,
                CycleSeconds = int.TryParse(CycleSecondsText, out var cs) && cs > 0 ? cs : 60,
                DataSet = (SelectedDataSet?.DataSet ?? StressDataSet.Large).ToString(),
                DurationSec = sec,
            };
            if (SelectedScenario?.IsBuiltIn == true)
            {
                // A built-in preset is a template: never append to it - "+ step" starts a new
                // user scenario with the current settings as its first step.
                _draftScenario = new Scenario { Name = LocOr("scenario_custom_name", "Мой сценарий") };
            }
            _draftScenario.Steps.Add(step);
            RefreshScenarioSteps();
            Status = string.Format(LocOr("stress_scenario_step_added_fmt", "Шаг добавлен: {0} — {1} с"), KindLabel(step.Kind), sec);
        }
        catch (Exception ex)
        {
            _statusKey = null;
            Status = string.Format(LocOr("stress_scenario_error_fmt", "Сценарий: {0}"), ex.Message);
        }
    }

    [RelayCommand]
    private void RemoveScenarioStep(ScenarioStepOption? option)
    {
        if (option is null) return;
        try
        {
            if (option.Index >= 0 && option.Index < _draftScenario.Steps.Count)
                _draftScenario.Steps.RemoveAt(option.Index);
            else
                _draftScenario.Steps.Remove(option.Step);
            RefreshScenarioSteps();
        }
        catch { /* ignore */ }
    }

    [RelayCommand]
    private void SaveCurrentScenario()
    {
        try
        {
            var name = (ProfileName ?? string.Empty).Trim();
            if (name.Length == 0 || ScenarioStore.SafeFileName(name).Length == 0)
            {
                _statusKey = null;
                Status = Loc.Instance["stress_scenario_name_required"];
                return;
            }
            if (_draftScenario.Steps.Count == 0)
            {
                _statusKey = null;
                Status = Loc.Instance["stress_scenario_empty"];
                return;
            }
            _draftScenario.Name = name;
            ScenarioStore.Save(_draftScenario, ScenariosDir);
            BuildScenarios(name);
            _suppressScenarioApply = true;
            SelectedScenario = Scenarios.FirstOrDefault(x => !x.IsBuiltIn && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            _suppressScenarioApply = false;
            _statusKey = null;
            Status = string.Format(Loc.Instance["stress_scenario_saved_fmt"], name);
        }
        catch (Exception ex)
        {
            _statusKey = null;
            Status = string.Format(LocOr("stress_scenario_error_fmt", "Сценарий: {0}"), ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task RunScenarioAsync()
    {
        if (IsRunning) return;

        var scenario = _draftScenario;
        if (scenario is null || scenario.Steps.Count == 0)
        {
            _statusKey = null;
            Status = Loc.Instance["stress_scenario_empty"];
            return;
        }
        if (!TryParseLimit(MaxTempText, out var maxTemp, allowEmpty: false))
        {
            Status = Loc.Instance["stress_no_temp"];
            return;
        }
        if (!TryParseLimit(MaxGpuTempText, out var maxGpuTemp, allowEmpty: true))
        {
            Status = Loc.Instance["stress_bad_gpu_temp"];
            return;
        }

        var steps = scenario.Steps.Where(s => s is not null).Select(s => s.Clone()).ToList();
        if (steps.Count == 0)
        {
            _statusKey = null;
            Status = Loc.Instance["stress_scenario_empty"];
            return;
        }

        var defaults = new StressConfig
        {
            MaxTemperatureC = maxTemp,
            MaxGpuTemperatureC = maxGpuTemp,
            StopOnFirstError = StopOnFirstError,
            Threads = _threads,
        };

        _tempCpu.Clear(); _tempGpu.Clear(); _loadCpu.Clear(); _loadGpu.Clear(); _clockCpu.Clear();
        ChartUpdated?.Invoke();
        ResetCurrent();
        BeginThrottlingRun();
        Progress = 0;

        int totalSec = Math.Max(1, steps.Sum(s => Math.Max(1, s.DurationSec)));
        _runTotalSeconds = totalSec;

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsRunning = true;
        AddLog(string.Format(LocOr("stress_scenario_started_fmt", "Сценарий «{0}»: шагов {1}, всего {2} с"),
            scenario.Name, steps.Count, totalSec));

        try
        {
            int doneSec = 0;
            int done = 0;
            foreach (var step in steps)
            {
                if (ct.IsCancellationRequested) break;

                var kind = StressKindParser.TryParse(step.Kind, out var k) ? k : StressKind.Cpu;
                var opt = Kinds.FirstOrDefault(o => o.Kind == kind);
                if (opt is not null) SelectedKind = opt;

                int stepSec = Math.Max(1, step.DurationSec);
                AddLog(string.Format(LocOr("stress_scenario_step_start_fmt", "[{0}/{1}] {2} — {3} с"),
                    done + 1, steps.Count, KindLabel(step.Kind), stepSec));

                int offset = doneSec;
                var progress = new Progress<StressSample>(s => OnScenarioSample(s, offset));
                var config = step.ToConfig(defaults);
                var result = await _runner.RunAsync(config, progress, ct);
                if (result is not null)
                {
                    string summary = string.IsNullOrWhiteSpace(result.Summary) ? Loc.Instance["stress_done"] : result.Summary;
                    AddLog(KindLabel(step.Kind) + ": " + summary);
                    _lastResult = result;
                    ApplySummary(result);
                    AppState.AddStress(result);
                }

                doneSec += stepSec;
                done++;
                Progress = Math.Clamp((double)doneSec / totalSec * 100.0, 0, 100);
            }

            if (!ct.IsCancellationRequested)
            {
                Progress = 100;
                SetStatusKey("stress_done");
                AddLog(string.Format(LocOr("stress_scenario_done_fmt", "Сценарий «{0}» завершён: шагов {1}"),
                    scenario.Name, done));
            }
            else
            {
                SetStatusKey("stress_cancelled");
            }
        }
        catch (OperationCanceledException)
        {
            SetStatusKey("stress_cancelled");
            AddLog(Status);
        }
        catch (Exception ex)
        {
            _statusKey = null;
            Status = string.Format(LocOr("stress_scenario_error_fmt", "Сценарий: {0}"), ex.Message);
            AddLog(Status);
        }
        finally
        {
            IsRunning = false;
            EndThrottlingRun();
            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }
    }

    private bool CanStart() => !IsRunning;
    private bool CanStop() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (IsRunning) return;

        if (!TryResolveDurationSeconds(out var durationSec))
        {
            Status = Loc.Instance["stress_bad_duration"];
            return;
        }

        if (!TryParseLimit(MaxTempText, out var maxTemp, allowEmpty: false))
        {
            Status = Loc.Instance["stress_no_temp"];
            return;
        }

        if (!TryParseLimit(MaxGpuTempText, out var maxGpuTemp, allowEmpty: true))
        {
            Status = Loc.Instance["stress_bad_gpu_temp"];
            return;
        }

        var kind = SelectedKind ?? new KindOption(StressKind.Cpu, "CPU");

        _tempCpu.Clear(); _tempGpu.Clear(); _loadCpu.Clear(); _loadGpu.Clear(); _clockCpu.Clear();
        ChartUpdated?.Invoke();
        Progress = 0;
        ResetCurrent();
        BeginThrottlingRun();
        _runTotalSeconds = durationSec;

        var config = new StressConfig
        {
            Kind = kind.Kind,
            Duration = TimeSpan.FromSeconds(durationSec),
            MaxTemperatureC = maxTemp,
            MaxGpuTemperatureC = maxGpuTemp,
            StopOnFirstError = StopOnFirstError,
            Threads = _threads,
            Mode = SelectedMode?.Mode ?? StressMode.Normal,
            LoadType = SelectedLoadType?.LoadType ?? StressLoadType.Steady,
            ThreadMode = SelectedThreadMode?.Mode ?? StressThreadMode.Auto,
            FixedThreads = int.TryParse(FixedThreadsText, out var ft) && ft > 0 ? ft : 0,
            StartCycle = int.TryParse(CycleStartText, out var sc) && sc >= 0 ? sc : 0,
            CycleSeconds = int.TryParse(CycleSecondsText, out var cs) && cs > 0 ? cs : 60,
            DataSet = SelectedDataSet?.DataSet ?? StressDataSet.Large
        };

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsRunning = true;
        SetStatusKey("stress_running");
        var tempText = maxTemp > 0
            ? maxTemp.ToString("0.#", CultureInfo.CurrentCulture) + " °C"
            : Loc.Instance["stress_no_limit"];
        AddLog(string.Format(Loc.Instance["stress_started_fmt"], kind.Title, FormatDuration(durationSec), tempText));

        try
        {
            var progress = new Progress<StressSample>(OnSample);
            var result = await _runner.RunAsync(config, progress, ct);

            if (result is not null)
            {
                var summary = string.IsNullOrWhiteSpace(result.Summary)
                    ? Loc.Instance["stress_done"]
                    : result.Summary;
                AddLog(summary);
                if (result.StoppedByTemperature)
                    AddLog(Loc.Instance["stress_temp_stop"]);
                if (result.StoppedByError)
                    AddLog(Loc.Instance["stress_error_stop"]);
                _lastResult = result;
                ApplySummary(result);
                AddLog($"{Loc.Instance["stress_summary"]}: {VerdictText}");
                AppState.AddStress(result);
            }

            if (!ct.IsCancellationRequested)
            {
                Progress = 100;
                SetStatusKey("stress_done");
            }
            else
            {
                SetStatusKey("stress_cancelled");
            }
        }
        catch (OperationCanceledException)
        {
            SetStatusKey("stress_cancelled");
            AddLog(Status);
        }
        catch (Exception ex)
        {
            _statusKey = null;
            Status = string.Format(Loc.Instance["stress_error"], ex.Message);
            AddLog(Status);
        }
        finally
        {
            IsRunning = false;
            EndThrottlingRun();
            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }
    }

    /// <summary>"Всё сразу" (express): CPU → memory → GPU → disk one after another, then the usual summary.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAllAsync()
    {
        if (IsRunning) return;

        if (!TryResolveDurationSeconds(out var durationSec))
        {
            Status = Loc.Instance["stress_bad_duration"];
            return;
        }
        if (!TryParseLimit(MaxTempText, out var maxTemp, allowEmpty: false))
        {
            Status = Loc.Instance["stress_no_temp"];
            return;
        }
        if (!TryParseLimit(MaxGpuTempText, out var maxGpuTemp, allowEmpty: true))
        {
            Status = Loc.Instance["stress_bad_gpu_temp"];
            return;
        }

        var kinds = new[] { StressKind.Cpu, StressKind.Memory, StressKind.Gpu, StressKind.Disk };
        int per = Math.Max(4, durationSec / kinds.Length);

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsRunning = true;
        Progress = 0;
        ResetCurrent();
        BeginThrottlingRun();
        _runTotalSeconds = per * kinds.Length;
        AddLog(string.Format(Loc.Instance["stress_express_started"], kinds.Length, per));

        try
        {
            int done = 0;
            foreach (var k in kinds)
            {
                if (ct.IsCancellationRequested) break;
                var opt = Kinds.FirstOrDefault(o => o.Kind == k);
                if (opt is not null) SelectedKind = opt;

                var config = new StressConfig
                {
                    Kind = k,
                    Duration = TimeSpan.FromSeconds(per),
                    MaxTemperatureC = maxTemp,
                    MaxGpuTemperatureC = maxGpuTemp,
                    StopOnFirstError = StopOnFirstError,
                    Threads = _threads,
                    Mode = SelectedMode?.Mode ?? StressMode.Normal,
                    LoadType = SelectedLoadType?.LoadType ?? StressLoadType.Steady,
                    ThreadMode = SelectedThreadMode?.Mode ?? StressThreadMode.Auto,
                    FixedThreads = int.TryParse(FixedThreadsText, out var ft) && ft > 0 ? ft : 0,
                    StartCycle = int.TryParse(CycleStartText, out var sc) && sc >= 0 ? sc : 0,
                    CycleSeconds = int.TryParse(CycleSecondsText, out var cs) && cs > 0 ? cs : 60,
                    DataSet = SelectedDataSet?.DataSet ?? StressDataSet.Large
                };

                var progress = new Progress<StressSample>(OnSample);
                var result = await _runner.RunAsync(config, progress, ct);
                if (result is not null)
                {
                    AddLog((opt?.Title ?? k.ToString()) + ": " + result.Summary);
                    ApplySummary(result);
                    AppState.AddStress(result);
                }
                done++;
                Progress = (double)done / kinds.Length * 100;
            }

            if (!ct.IsCancellationRequested)
            {
                Progress = 100;
                SetStatusKey("stress_done");
            }
            else
            {
                SetStatusKey("stress_cancelled");
            }
        }
        catch (OperationCanceledException)
        {
            SetStatusKey("stress_cancelled");
            AddLog(Status);
        }
        catch (Exception ex)
        {
            _statusKey = null;
            Status = string.Format(Loc.Instance["stress_error"], ex.Message);
            AddLog(Status);
        }
        finally
        {
            IsRunning = false;
            EndThrottlingRun();
            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        try { _cts?.Cancel(); } catch { }
    }

    private void AddLog(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Logs.Add(text);
        StressLog.Append(text);
        try
        {
            OpenLogCommand.NotifyCanExecuteChanged();
            OpenLogFolderCommand.NotifyCanExecuteChanged();
        }
        catch { }
    }

    private bool CanOpenLog() => StressLog.Exists;

    [RelayCommand(CanExecute = nameof(CanOpenLog))]
    private void OpenLog()
    {
        if (!StressLog.Exists) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = StressLog.FilePath, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["stress_log_open_error"], ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenLog))]
    private void OpenLogFolder()
    {
        if (!StressLog.Exists) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{StressLog.FilePath}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["stress_log_open_error"], ex.Message);
        }
    }

    private void ApplySummary(StressResult result)
    {
        if (result is null) return;
        try
        {
            HasSummary = true;
            SummaryText = string.IsNullOrWhiteSpace(result.Summary) ? Loc.Instance["stress_done"] : result.Summary;

            bool hasTemp = result.MinTempC > 0 || result.AvgTempC > 0 || result.MaxTempC > 0;
            SummaryTemp = hasTemp
                ? string.Format(Loc.Instance["stress_sum_temp_fmt"], result.MinTempC, result.AvgTempC, result.MaxTempC)
                : "—";
            SummaryLoad = $"{result.AvgCpuLoadPct.ToString("0.0", CultureInfo.CurrentCulture)} %";
            SummaryClock = result.AvgCpuClockMhz > 0
                ? $"{result.AvgCpuClockMhz.ToString("0", CultureInfo.CurrentCulture)} MHz"
                : "—";
            string tunit = result.ThroughputUnit ?? string.Empty;
            SummaryThroughput = (result.ThroughputAvg > 0 || !string.IsNullOrEmpty(tunit))
                ? $"{result.ThroughputAvg.ToString("0.0", CultureInfo.CurrentCulture)} {tunit}".Trim()
                : "—";
            SummaryErrors = result.Errors.ToString(CultureInfo.CurrentCulture);
            SummaryTempStop = result.StoppedByTemperature ? Loc.Instance["common_yes"] : Loc.Instance["common_no"];

            if (result.Errors > 0 && result.StoppedByTemperature)
            {
                VerdictText = string.Format(Loc.Instance["stress_verdict_both"], result.Errors);
                VerdictBrush = "#F85149";
            }
            else if (result.Errors > 0)
            {
                VerdictText = string.Format(Loc.Instance["stress_verdict_errors"], result.Errors);
                VerdictBrush = "#F85149";
            }
            else if (result.StoppedByTemperature)
            {
                VerdictText = Loc.Instance["stress_verdict_temp"];
                VerdictBrush = "#D29922";
            }
            else
            {
                VerdictText = Loc.Instance["stress_verdict_ok"];
                VerdictBrush = "#3FB950";
            }
        }
        catch { }
    }

    private void ResetCurrent()
    {
        CurTemp = "—"; CurLoad = "—"; CurClock = "—"; CurPower = "—";
        CurRam = "—"; CurGpuTemp = "—"; CurGpuLoad = "—"; CurThroughput = "—";
        CurVolt12 = "—"; CurVolt5 = "—"; CurVolt33 = "—"; CurVcore = "—";
        CurFanCpu = "—"; CurFanGpu = "—"; CurGpuPower = "—"; CurGpuClock = "—";
    }

    private void OnSample(StressSample s)
    {
        if (s is null) return;
        ApplySample(s);
        if (IsRunning) ObserveThrottling(s);

        var totalSec = _runTotalSeconds;
        if (totalSec <= 0 && SelectedDuration is { IsCustom: false }) totalSec = SelectedDuration.TotalSeconds;
        if (totalSec > 0 && s.Seconds >= 0)
            Progress = Math.Clamp(s.Seconds / totalSec * 100.0, 0, 100);
    }

    private void OnScenarioSample(StressSample s, double offsetSeconds)
    {
        if (s is null) return;
        ApplySample(s);
        if (IsRunning) ObserveThrottling(s);
        if (_runTotalSeconds > 0 && s.Seconds >= 0)
            Progress = Math.Clamp((offsetSeconds + s.Seconds) / _runTotalSeconds * 100.0, 0, 100);
    }

    // ------------------------------------------------------------------ real-time throttling alerts

    private void BeginThrottlingRun()
    {
        try { _throttleAlerts.Reset(); } catch { }
        ThrottlingCount = 0;
    }

    private void EndThrottlingRun()
    {
        try { _throttleAlerts.Reset(); } catch { }
        ThrottlingCount = 0;
    }

    /// <summary>
    /// Feeds one stress sample to the throttling detector. On a NEW event: logs the details,
    /// updates the red badge counter, and (rate-limited to one per 15 s) shows a tray toast + sound.
    /// </summary>
    private void ObserveThrottling(StressSample s)
    {
        try
        {
            var result = _throttleAlerts.Observe(s);
            if (!result.HasNewEvents) return;

            ThrottlingCount = _throttleAlerts.EventCount;

            foreach (var ev in result.NewEvents)
                AddLog(FormatThrottlingEvent(ev, result.PeakClockMhz));

            if (result.ToastDue && result.NewEvents.Count > 0)
            {
                string title = LocOr("stress_throttle_toast_title", "AIO-ST: троттлинг");
                string message = FormatThrottlingEvent(result.NewEvents[0], result.PeakClockMhz);
                ShowThrottlingToast(title, message);
            }
        }
        catch { /* throttling alerts must never break the stress run */ }
    }

    private static bool IsValidTemp(double temp) => double.IsFinite(temp) && temp > 0 && temp < 150;

    private static string FormatThrottlingEvent(ThrottlingEvent ev, double peakClockMhz)
    {
        string kindKey = ev.Kind switch
        {
            ThrottlingKind.Frequency => "stress_throttling_kind_frequency",
            ThrottlingKind.Temperature => "stress_throttling_kind_temperature",
            _ => "stress_throttling_kind_general"
        };
        string kindFallback = ev.Kind switch
        {
            ThrottlingKind.Frequency => "частотный",
            ThrottlingKind.Temperature => "температурный",
            _ => "общий"
        };
        string kind = LocOr(kindKey, kindFallback);

        string detail;
        if (ev.Kind == ThrottlingKind.Temperature)
        {
            detail = string.Format(
                CultureInfo.CurrentCulture,
                LocOr("stress_throttling_temp", "{0} °C"),
                ev.TempC.ToString("0.#", CultureInfo.CurrentCulture));
        }
        else
        {
            double peak = peakClockMhz > 0 ? peakClockMhz : ev.ClockMhz;
            detail = string.Format(
                CultureInfo.CurrentCulture,
                LocOr("stress_throttling_clock", "частота {0}→{1} МГц"),
                peak.ToString("0", CultureInfo.CurrentCulture),
                ev.ClockMhz.ToString("0", CultureInfo.CurrentCulture));
            if (IsValidTemp(ev.TempC))
            {
                detail += ", " + string.Format(
                    CultureInfo.CurrentCulture,
                    LocOr("stress_throttling_temp", "{0} °C"),
                    ev.TempC.ToString("0.#", CultureInfo.CurrentCulture));
            }
        }

        return string.Format(
            CultureInfo.CurrentCulture,
            LocOr("stress_throttle_log_fmt", "Троттлинг ({0}): {1}"),
            kind,
            detail);
    }

    /// <summary>Tray balloon (same TrayIcon as temperature alerts) + exclamation sound; never throws.</summary>
    private static void ShowThrottlingToast(string title, string message)
    {
        try
        {
            var app = System.Windows.Application.Current;
            MainWindow? main = app?.MainWindow as MainWindow;
            if (main is null && app is not null)
            {
                foreach (var w in app.Windows)
                {
                    if (w is MainWindow m) { main = m; break; }
                }
            }
            main?.TrayIcon.ShowBalloonTip(title, message, Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Warning);
        }
        catch { }
        try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
    }

    private void ApplySample(StressSample s)
    {
        CurTemp = $"{s.CpuTempC.ToString("0.0", CultureInfo.CurrentCulture)} °C";
        CurLoad = $"{s.CpuLoadPct.ToString("0", CultureInfo.CurrentCulture)} %";
        CurClock = $"{s.CpuClockMhz.ToString("0", CultureInfo.CurrentCulture)} MHz";
        CurPower = $"{s.CpuPowerW.ToString("0.0", CultureInfo.CurrentCulture)} W";
        CurRam = $"{s.RamUsedPct.ToString("0", CultureInfo.CurrentCulture)} %";
        CurGpuTemp = $"{s.GpuTempC.ToString("0.0", CultureInfo.CurrentCulture)} °C";
        CurGpuLoad = $"{s.GpuLoadPct.ToString("0", CultureInfo.CurrentCulture)} %";
        CurThroughput = $"{s.ThroughputMbps.ToString("0.0", CultureInfo.CurrentCulture)} Mbps";

        AddPoint(_tempCpu, s.CpuTempC);
        AddPoint(_tempGpu, s.GpuTempC);
        AddPoint(_loadCpu, s.CpuLoadPct);
        AddPoint(_loadGpu, s.GpuLoadPct);
        AddPoint(_clockCpu, s.CpuClockMhz);
        AddPoint(_ram, s.RamUsedPct);
        try
        {
            if (_sensors is not null)
            {
                var live = SensorReading.From(_sensors.GetAll());
                if (live.GpuClock.HasValue) AddPoint(_clockGpu, live.GpuClock.Value);
                if (live.NetPct.HasValue) AddPoint(_net, live.NetPct.Value);
            }
        }
        catch { }

        ChartUpdated?.Invoke();
    }

    private static void AddPoint(List<double> list, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) value = 0;
        list.Add(value);
        if (list.Count > MaxPoints) list.RemoveRange(0, list.Count - MaxPoints);
    }

    public void StopLive()
    {
        try { _liveTimer.Stop(); } catch { }
    }

    // ------------------------------------------------------------------ live sensors

    private sealed class SensorReading
    {
        public double? CpuTemp, CpuLoad, CpuClock, CpuPower;
        public double? GpuTemp, GpuLoad, GpuPower, GpuClock;
        public double? FanCpu, FanGpu, RamPct, NetPct;
        public double? Volt12, Volt5, Volt33, Vcore;

        public static SensorReading From(IReadOnlyList<SensorItem>? items)
        {
            var r = new SensorReading();
            if (items is null) return r;

            double? cpuTempPref = null, cpuTempFallback = null, gpuTemp = null;
            double? cpuLoadPref = null, cpuLoadFallback = null, gpuLoadPref = null, gpuLoadFallback = null, ramLoad = null;
            double? cpuClockPref = null, cpuClockFallback = null, gpuClock = null;
            double? cpuPowerPref = null, cpuPowerFallback = null, gpuPower = null;
            double? fanCpu = null, fanGpu = null;
            double? netLoad = null;
            double? v12 = null, v5 = null, v33 = null, vcore = null;

            foreach (var s in items)
            {
                if (s is null) continue;
                string hw = s.Hardware ?? string.Empty;
                string name = s.Name ?? string.Empty;
                double val = s.Value;
                if (double.IsNaN(val) || double.IsInfinity(val)) continue;

                bool isGpu = SensorClassifier.IsGpu(s);
                bool isMem = SensorClassifier.IsMemory(s);
                bool isCpu = SensorClassifier.IsCpu(s);

                switch (s.Kind)
                {
                    case SensorKind.Temperature:
                        if (isGpu)
                        {
                            gpuTemp = Max(gpuTemp, val);
                        }
                        else if (isCpu)
                        {
                            // LHM reports "CPU Core #N Distance to TjMax" as Temperature, but it is the
                            // headroom to TjMax (bigger = cooler) — skip it. Prefer Package / Core Max / Tctl / Tdie.
                            if (name.Contains("Distance", StringComparison.OrdinalIgnoreCase)
                                || name.Contains("TjMax", StringComparison.OrdinalIgnoreCase))
                                break;
                            if (name.Contains("Package", StringComparison.OrdinalIgnoreCase)
                                || name.Contains("Core Max", StringComparison.OrdinalIgnoreCase)
                                || name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                                || name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
                                cpuTempPref = Max(cpuTempPref, val);
                            else
                                cpuTempFallback = Max(cpuTempFallback, val);
                        }
                        break;
                    case SensorKind.Load:
                        if (isGpu)
                        {
                            // "GPU Bus", "GPU Memory", "GPU Power", "GPU Board Power", "D3D ..." are NOT core load:
                            // GPU Bus can read 100% while the GPU is idle. Use GPU Core, fall back to D3D 3D.
                            if (name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
                                gpuLoadPref = Max(gpuLoadPref, val);
                            else if (name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase))
                                gpuLoadFallback = Max(gpuLoadFallback, val);
                        }
                        else if (name.Contains("Network Utilization", StringComparison.OrdinalIgnoreCase))
                        {
                            netLoad = Max(netLoad, val);
                        }
                        else if (isCpu && !isMem)
                        {
                            if (name.Contains("Total", StringComparison.OrdinalIgnoreCase)
                                || name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                                cpuLoadPref = Max(cpuLoadPref, val);
                            else
                                cpuLoadFallback = Max(cpuLoadFallback, val);
                        }
                        else if (isMem)
                        {
                            ramLoad = Max(ramLoad, val);
                        }
                        break;
                    case SensorKind.Clock:
                        if (isGpu) gpuClock = Max(gpuClock, val);
                        else if (isCpu)
                        {
                            if (name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                                cpuClockPref = Max(cpuClockPref, val);
                            else
                                cpuClockFallback = Max(cpuClockFallback, val);
                        }
                        break;
                    case SensorKind.Power:
                        if (isGpu) gpuPower = Max(gpuPower, val);
                        else if (isCpu)
                        {
                            if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                                cpuPowerPref = Max(cpuPowerPref, val);
                            else
                                cpuPowerFallback = Max(cpuPowerFallback, val);
                        }
                        break;
                    case SensorKind.Fan:
                        if (isGpu || name.Contains("GPU", StringComparison.OrdinalIgnoreCase))
                            fanGpu = Max(fanGpu, val);
                        else if (name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
                            fanCpu = Max(fanCpu, val);
                        break;
                    case SensorKind.Voltage:
                        var nl = name.ToLowerInvariant();
                        if (nl.Contains("12v")) v12 = Max(v12, val);
                        else if (nl.Contains("3.3v") || nl.Contains("3v3")) v33 = Max(v33, val);
                        else if (nl.Contains("5v")) v5 = Max(v5, val);
                        else if (nl.Contains("vcore") || nl.Contains("v core")) vcore = Max(vcore, val);
                        break;
                }
            }

            r.CpuTemp = cpuTempPref ?? cpuTempFallback;
            r.CpuLoad = cpuLoadPref ?? cpuLoadFallback;
            r.CpuClock = cpuClockPref ?? cpuClockFallback;
            r.CpuPower = cpuPowerPref ?? cpuPowerFallback;
            r.GpuTemp = gpuTemp;
            r.GpuLoad = gpuLoadPref.HasValue && gpuLoadPref.Value > 0
                ? gpuLoadPref
                : (gpuLoadFallback ?? gpuLoadPref);
            r.GpuPower = gpuPower;
            r.GpuClock = gpuClock;
            r.FanCpu = fanCpu;
            r.FanGpu = fanGpu;
            r.RamPct = ramLoad;
            r.NetPct = netLoad;
            r.Volt12 = v12;
            r.Volt5 = v5;
            r.Volt33 = v33;
            r.Vcore = vcore;
            return r;
        }

        private static double? Max(double? current, double value)
            => !current.HasValue || value > current.Value ? value : current;
    }

    // ------------------------------------------------------------------ RAM fallback

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private static double? ReadMemoryLoadPct()
    {
        try
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref m)) return m.dwMemoryLoad;
        }
        catch { }
        return null;
    }
}
