using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Stress.Models;

namespace AIO.St.App.ViewModels;

public partial class BenchmarkViewModel : ObservableObject
{
    public ObservableCollection<BenchmarkResult> Results { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    private bool _isRunning;

    [ObservableProperty] private string _status = string.Empty;

    public BenchmarkViewModel()
    {
        Status = Loc.Instance["common_ready"];
    }

    private bool CanRun() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (IsRunning) return;
        IsRunning = true;
        Status = Loc.Instance["bench_running"];
        Results.Clear();

        try
        {
            var progress = new Progress<string>(_ => { });
            var list = await Task.Run(() => BenchmarkRunner.RunAll(progress));
            foreach (var r in list) Results.Add(r);
            AppState.AddBenchmarks(list);
            Status = Loc.Instance["bench_done"];
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.Instance["bench_error"], ex.Message);
        }
        finally
        {
            IsRunning = false;
        }
    }
}
