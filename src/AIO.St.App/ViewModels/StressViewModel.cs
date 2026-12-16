using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;

namespace AIO.St.App.ViewModels;

public partial class KindOption : ObservableObject
{
    public StressKind Kind { get; }
    [ObservableProperty] private string _title;
    public KindOption(StressKind kind, string title) { Kind = kind; _title = title; }
}

public partial class DurationOption : ObservableObject
{
    public int Minutes { get; }
    [ObservableProperty] private string _title;
    public DurationOption(int minutes, string title) { Minutes = minutes; _title = title; }
}

public partial class StressViewModel : ObservableObject
{
    private readonly StressTestRunner _runner;
    private readonly ISensorService? _sensors;
    private CancellationTokenSource? _cts;

    private const int MaxPoints = 600;
    private readonly List<double> _tempCpu = new();
    private readonly List<double> _tempGpu = new();
    private readonly List<double> _loadCpu = new();
    private readonly List<double> _loadGpu = new();

    public ObservableCollection<KindOption> Kinds { get; } = new();
    public ObservableCollection<DurationOption> Durations { get; } = new();
    public ObservableCollection<string> Logs { get; } = new();

    [ObservableProperty] private KindOption? _selectedKind;
    [ObservableProperty] private DurationOption? _selectedDuration;
    [ObservableProperty] private string _maxTempText = "90";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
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

    public event Action? ChartUpdated;

    public IReadOnlyList<double> TempCpuPoints => _tempCpu;
    public IReadOnlyList<double> TempGpuPoints => _tempGpu;
    public IReadOnlyList<double> LoadCpuPoints => _loadCpu;
    public IReadOnlyList<double> LoadGpuPoints => _loadGpu;

    public StressViewModel(StressTestRunner runner, ISensorService? sensors)
    {
        _runner = runner;
        _sensors = sensors;
        Status = Loc.Instance["stress_idle"];
        BuildOptions();
        Loc.Instance.PropertyChanged += (_, _) => BuildOptions();
    }

    private void BuildOptions()
    {
        var prevKind = SelectedKind?.Kind ?? StressKind.Cpu;
        var prevDuration = SelectedDuration?.Minutes ?? 15;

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

        Durations.Clear();
        foreach (var m in new[] { 15, 30, 60, 120 })
            Durations.Add(new DurationOption(m, $"{m} {Loc.Instance["stress_minutes"]}"));
        SelectedDuration = Durations.FirstOrDefault(x => x.Minutes == prevDuration) ?? Durations.FirstOrDefault();
    }

    private bool CanStart() => !IsRunning;
    private bool CanStop() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (IsRunning) return;

        var raw = (MaxTempText ?? string.Empty).Trim().Replace(',', '.');
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var maxTemp) || maxTemp <= 0)
        {
            Status = Loc.Instance["stress_no_temp"];
            return;
        }

        var kind = SelectedKind ?? new KindOption(StressKind.Cpu, "CPU");
        var minutes = SelectedDuration?.Minutes ?? 15;

        _tempCpu.Clear(); _tempGpu.Clear(); _loadCpu.Clear(); _loadGpu.Clear();
        ChartUpdated?.Invoke();
        Progress = 0;
        ResetCurrent();

        var config = new StressConfig
        {
            Kind = kind.Kind,
            Duration = TimeSpan.FromMinutes(minutes),
            MaxTemperatureC = maxTemp
        };

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsRunning = true;
        Status = Loc.Instance["stress_running"];
        Logs.Add(string.Format(Loc.Instance["stress_started"], kind.Title, minutes, maxTemp));

        try
        {
            var progress = new Progress<StressSample>(OnSample);
            var result = await _runner.RunAsync(config, progress, ct);

            if (result is not null)
            {
                Logs.Add(string.IsNullOrWhiteSpace(result.Summary)
                    ? Loc.Instance["stress_done"]
                    : result.Summary);
                if (result.StoppedByTemperature)
                    Logs.Add(Loc.Instance["stress_temp_stop"]);
                AppState.AddStress(result);
            }

            if (!ct.IsCancellationRequested)
            {
                Progress = 100;
                Status = Loc.Instance["stress_done"];
            }
            else
            {
                Status = Loc.Instance["stress_cancelled"];
            }
        }
        catch (OperationCanceledException)
        {
            Status = Loc.Instance["stress_cancelled"];
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["stress_error"], ex.Message);
            Logs.Add(Status);
        }
        finally
        {
            IsRunning = false;
            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        try { _cts?.Cancel(); } catch { }
    }

    private void ResetCurrent()
    {
        CurTemp = "—"; CurLoad = "—"; CurClock = "—"; CurPower = "—";
        CurRam = "—"; CurGpuTemp = "—"; CurGpuLoad = "—"; CurThroughput = "—";
    }

    private void OnSample(StressSample s)
    {
        if (s is null) return;

        CurTemp = $"{s.CpuTempC:0.0} °C";
        CurLoad = $"{s.CpuLoadPct:0} %";
        CurClock = $"{s.CpuClockMhz:0} MHz";
        CurPower = $"{s.CpuPowerW:0.0} W";
        CurRam = $"{s.RamUsedPct:0} %";
        CurGpuTemp = $"{s.GpuTempC:0.0} °C";
        CurGpuLoad = $"{s.GpuLoadPct:0} %";
        CurThroughput = $"{s.ThroughputMbps:0.0} Mbps";

        AddPoint(_tempCpu, s.CpuTempC);
        AddPoint(_tempGpu, s.GpuTempC);
        AddPoint(_loadCpu, s.CpuLoadPct);
        AddPoint(_loadGpu, s.GpuLoadPct);

        var totalSec = (SelectedDuration?.Minutes ?? 15) * 60.0;
        if (totalSec > 0 && s.Seconds >= 0)
            Progress = Math.Clamp(s.Seconds / totalSec * 100.0, 0, 100);

        ChartUpdated?.Invoke();
    }

    private static void AddPoint(List<double> list, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) value = 0;
        list.Add(value);
        if (list.Count > MaxPoints) list.RemoveRange(0, list.Count - MaxPoints);
    }
}
