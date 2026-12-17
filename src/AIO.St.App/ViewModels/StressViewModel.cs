using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Core.Models;
using AIO.St.Core.Services;
using AIO.St.Stress;
using AIO.St.Stress.Models;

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
    [ObservableProperty] private string _title;
    public DurationOption(int minutes, string title) { Minutes = minutes; _title = title; }
    public override string ToString() => Title;
}

public partial class ChartSeriesOption : ObservableObject
{
    public string Key { get; }
    [ObservableProperty] private string _title;
    public ChartSeriesOption(string key, string title) { Key = key; _title = title; }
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

    private const int MaxPoints = 120;
    private readonly List<double> _tempCpu = new();
    private readonly List<double> _tempGpu = new();
    private readonly List<double> _loadCpu = new();
    private readonly List<double> _loadGpu = new();
    private readonly List<double> _clockCpu = new();

    public ObservableCollection<KindOption> Kinds { get; } = new();
    public ObservableCollection<DurationOption> Durations { get; } = new();
    public ObservableCollection<ChartSeriesOption> SeriesOptions { get; } = new();
    public ObservableCollection<string> Logs { get; } = new();

    [ObservableProperty] private KindOption? _selectedKind;
    [ObservableProperty] private DurationOption? _selectedDuration;
    [ObservableProperty] private ChartSeriesOption? _selectedSeries;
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

    public event Action? ChartUpdated;

    public IReadOnlyList<double> TempCpuPoints => _tempCpu;
    public IReadOnlyList<double> TempGpuPoints => _tempGpu;
    public IReadOnlyList<double> LoadCpuPoints => _loadCpu;
    public IReadOnlyList<double> LoadGpuPoints => _loadGpu;
    public IReadOnlyList<double> ClockCpuPoints => _clockCpu;

    public StressViewModel(StressTestRunner runner, ISensorService? sensors)
    {
        _runner = runner;
        _sensors = sensors;
        Status = Loc.Instance["stress_idle"];
        BuildOptions();

        _liveIntervalMs = ReadPollInterval();
        _liveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(_liveIntervalMs)
        };
        _liveTimer.Tick += OnLiveTick;
        _liveTimer.Start();
        _ = LiveTickAsync();

        Loc.Instance.PropertyChanged += (_, _) => BuildOptions();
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
        var prevDuration = SelectedDuration?.Minutes ?? 15;
        var prevSeries = SelectedSeries?.Key ?? "both";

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

        SeriesOptions.Clear();
        SeriesOptions.Add(new ChartSeriesOption("both", Loc.Instance["stress_series_both"]));
        SeriesOptions.Add(new ChartSeriesOption("cpu_temp", Loc.Instance["stress_series_cpu_temp"]));
        SeriesOptions.Add(new ChartSeriesOption("cpu_load", Loc.Instance["stress_series_cpu_load"]));
        SeriesOptions.Add(new ChartSeriesOption("gpu_temp", Loc.Instance["stress_series_gpu_temp"]));
        SeriesOptions.Add(new ChartSeriesOption("gpu_load", Loc.Instance["stress_series_gpu_load"]));
        SeriesOptions.Add(new ChartSeriesOption("cpu_clock", Loc.Instance["stress_series_cpu_clock"]));
        SelectedSeries = SeriesOptions.FirstOrDefault(x => x.Key == prevSeries) ?? SeriesOptions.FirstOrDefault();

        if (_lastResult is not null) ApplySummary(_lastResult);
    }

    partial void OnSelectedSeriesChanged(ChartSeriesOption? value)
    {
        ChartUpdated?.Invoke();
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

        _tempCpu.Clear(); _tempGpu.Clear(); _loadCpu.Clear(); _loadGpu.Clear(); _clockCpu.Clear();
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
        AddLog(string.Format(Loc.Instance["stress_started"], kind.Title, minutes, maxTemp));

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
                _lastResult = result;
                ApplySummary(result);
                AddLog($"{Loc.Instance["stress_summary"]}: {VerdictText}");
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
            AddLog(Status);
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["stress_error"], ex.Message);
            AddLog(Status);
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

    public void StopLive()
    {
        try { _liveTimer.Stop(); } catch { }
    }

    // ------------------------------------------------------------------ live sensors

    private sealed class SensorReading
    {
        public double? CpuTemp, CpuLoad, CpuClock, CpuPower;
        public double? GpuTemp, GpuLoad, GpuPower, GpuClock;
        public double? FanCpu, FanGpu, RamPct;
        public double? Volt12, Volt5, Volt33, Vcore;

        public static SensorReading From(IReadOnlyList<SensorItem>? items)
        {
            var r = new SensorReading();
            if (items is null) return r;

            double? cpuTemp = null, gpuTemp = null;
            double? cpuLoadPref = null, cpuLoadFallback = null, gpuLoad = null, ramLoad = null;
            double? cpuClockPref = null, cpuClockFallback = null, gpuClock = null;
            double? cpuPowerPref = null, cpuPowerFallback = null, gpuPower = null;
            double? fanCpu = null, fanGpu = null;
            double? v12 = null, v5 = null, v33 = null, vcore = null;

            foreach (var s in items)
            {
                if (s is null) continue;
                string hw = s.Hardware ?? string.Empty;
                string name = s.Name ?? string.Empty;
                double val = s.Value;
                if (double.IsNaN(val) || double.IsInfinity(val)) continue;

                bool isGpu = hw.Contains("GPU", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("GeForce", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("Graphics", StringComparison.OrdinalIgnoreCase);
                bool isMem = hw.Contains("Memory", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("RAM", StringComparison.OrdinalIgnoreCase);
                bool isCpu = !isGpu && (hw.Contains("CPU", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("Processor", StringComparison.OrdinalIgnoreCase)
                             || hw.Contains("Core", StringComparison.OrdinalIgnoreCase)
                             || name.StartsWith("CPU", StringComparison.OrdinalIgnoreCase));

                switch (s.Kind)
                {
                    case SensorKind.Temperature:
                        if (isGpu) gpuTemp = Max(gpuTemp, val);
                        else if (isCpu) cpuTemp = Max(cpuTemp, val);
                        break;
                    case SensorKind.Load:
                        if (isGpu)
                        {
                            gpuLoad = Max(gpuLoad, val);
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

            r.CpuTemp = cpuTemp;
            r.CpuLoad = cpuLoadPref ?? cpuLoadFallback;
            r.CpuClock = cpuClockPref ?? cpuClockFallback;
            r.CpuPower = cpuPowerPref ?? cpuPowerFallback;
            r.GpuTemp = gpuTemp;
            r.GpuLoad = gpuLoad;
            r.GpuPower = gpuPower;
            r.GpuClock = gpuClock;
            r.FanCpu = fanCpu;
            r.FanGpu = fanGpu;
            r.RamPct = ramLoad;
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
