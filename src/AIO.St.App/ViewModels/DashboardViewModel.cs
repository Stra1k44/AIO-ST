using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    public static bool CountersUnavailable(SmartInfo s) =>
        s.TemperatureC == 0 && s.Wear == 0 && s.PowerOnHours <= 0;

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

public partial class DashboardViewModel : ObservableObject
{
    private readonly IHardwareCollector _hardware;
    private readonly ISmartService _smart;
    private readonly IEventLogService _events;
    private readonly ISensorService _sensors;
    private readonly IVerdictService _verdict = new VerdictService();

    public ObservableCollection<SmartRow> SmartItems { get; } = new();
    public ObservableCollection<string> TopProviders { get; } = new();
    public ObservableCollection<EventGroup> EventGroups { get; } = new();
    public ObservableCollection<EventItem> EventItems { get; } = new();
    public ObservableCollection<VerdictItem> VerdictItems { get; } = new();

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

    private List<SmartInfo> _rawSmart = new();
    private List<VerdictItem> _rawVerdict = new();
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

            if (hw is not null) SetStatusKey("common_ready");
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
