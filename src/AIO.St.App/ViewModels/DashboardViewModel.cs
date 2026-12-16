using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.Core.Models;
using AIO.St.Core.Services;

namespace AIO.St.App.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly IHardwareCollector _hardware;
    private readonly ISmartService _smart;
    private readonly IEventLogService _events;

    public ObservableCollection<SmartInfo> SmartItems { get; } = new();
    public ObservableCollection<string> TopProviders { get; } = new();
    public ObservableCollection<EventItem> EventItems { get; } = new();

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
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private bool _hasSmart;
    [ObservableProperty] private bool _hasEvents;

    public DashboardViewModel(IHardwareCollector hardware, ISmartService smart, IEventLogService events)
    {
        _hardware = hardware;
        _smart = smart;
        _events = events;
        _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = Loc.Instance["common_loading"];

        try
        {
            var hw = await Task.Run(() =>
            {
                try { return _hardware.Collect(); }
                catch { return null; }
            });

            if (hw is not null) ApplyHardware(hw);
            else Status = Loc.Instance["dash_load_failed"];

            var smart = await Task.Run(() =>
            {
                try { return _smart.Collect() ?? new List<SmartInfo>(); }
                catch { return new List<SmartInfo>(); }
            });

            SmartItems.Clear();
            foreach (var s in smart) SmartItems.Add(s);
            HasSmart = SmartItems.Count > 0;

            var ev = await Task.Run(() =>
            {
                try { return _events.Collect(7); }
                catch { return null; }
            });

            TopProviders.Clear();
            EventItems.Clear();
            TotalErrors = ev?.TotalErrors ?? 0;
            TotalWarnings = ev?.TotalWarnings ?? 0;
            if (ev?.TopProviders is not null)
                foreach (var p in ev.TopProviders) TopProviders.Add(p);
            if (ev?.Items is not null)
                foreach (var i in ev.Items) EventItems.Add(i);
            HasEvents = EventItems.Count > 0 || TopProviders.Count > 0;

            if (hw is not null) Status = Loc.Instance["common_ready"];
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyHardware(HardwareInfo hw)
    {
        Board = $"{hw.BoardManufacturer} {hw.BoardProduct}".Trim();
        Bios = $"{hw.BiosVersion} ({hw.BiosDate})".Trim();
        Cpu = $"{hw.CpuName} — {hw.CpuCores} C / {hw.CpuThreads} T";
        Ram = $"{hw.RamTotalGb:0.#} GB";
        RamModules = hw.RamModules ?? string.Empty;
        Disks = hw.Disks ?? string.Empty;
        Gpus = hw.Gpus ?? string.Empty;
        Os = $"{hw.OsCaption} (build {hw.OsBuild})".Trim();
        Host = hw.HostName ?? string.Empty;
    }
}
