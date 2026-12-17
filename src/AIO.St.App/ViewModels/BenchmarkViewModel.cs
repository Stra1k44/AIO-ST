using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AIO.St.App.Localization;
using AIO.St.App.Services;
using AIO.St.Stress.Models;

namespace AIO.St.App.ViewModels;

/// <summary>One row of the history/comparison block: current score vs previous saved score.</summary>
public sealed class BenchmarkHistoryRow
{
    public string Name { get; init; } = "";
    public double Score { get; init; }
    public string ScoreText { get; init; } = "";
    public string Unit { get; init; } = "";
    public double? PrevScore { get; init; }
    public string PrevScoreText { get; init; } = "—";
    public string DeltaText { get; init; } = "—";
}

public partial class BenchmarkViewModel : ObservableObject
{
    public ObservableCollection<BenchmarkResult> Results { get; } = new();
    public ObservableCollection<BenchmarkHistoryRow> HistoryRows { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    private bool _isRunning;

    [ObservableProperty] private string _status = string.Empty;

    [ObservableProperty] private string _historyCaption = string.Empty;

    public BenchmarkViewModel()
    {
        Status = Loc.Instance["common_ready"];
        LoadLatestSaved();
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
            UpdateHistoryAfterRun(list);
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

    private void LoadLatestSaved()
    {
        var recent = BenchHistory.LoadRecent(2);
        HistoryRows.Clear();
        if (recent.Count == 0)
        {
            HistoryCaption = "Сохранённых замеров пока нет — нажмите «Запустить бенчмарк»";
            return;
        }

        var latest = recent[0];
        var previous = recent.Count > 1 ? recent[1] : null;
        var prevMap = BuildPrevMap(previous);

        foreach (var e in latest.Entries)
        {
            double? prev = prevMap.TryGetValue(e.Name ?? "", out var p) ? p : null;
            HistoryRows.Add(MakeRow(e.Name ?? "", e.Score, e.Unit ?? "", prev));
        }

        var when = latest.SavedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture)
                   ?? latest.FileName;
        HistoryCaption = previous is null
            ? $"Последний сохранённый замер: {when} — прошлого замера нет"
            : $"Последний сохранённый замер: {when} — сравнение с замером от {FormatWhen(previous)}";
    }

    private void UpdateHistoryAfterRun(IReadOnlyList<BenchmarkResult> current)
    {
        List<BenchSnapshot> recentBefore;
        try { recentBefore = BenchHistory.LoadRecent(1); }
        catch { recentBefore = new List<BenchSnapshot>(); }

        var previous = recentBefore.FirstOrDefault();
        string? savedPath = null;
        string? saveError = null;
        try { savedPath = BenchHistory.Save(current); }
        catch (Exception ex) { saveError = ex.Message; }

        var prevMap = BuildPrevMap(previous);
        HistoryRows.Clear();
        foreach (var r in current)
        {
            double? prev = prevMap.TryGetValue(r.Name ?? "", out var p) ? p : null;
            HistoryRows.Add(MakeRow(r.Name ?? "", r.Score, r.Unit ?? "", prev));
        }

        if (saveError is not null)
            HistoryCaption = $"Замер выполнен, но сохранить историю не удалось: {saveError}";
        else if (previous is null)
            HistoryCaption = $"Замер сохранён: {Path.GetFileName(savedPath)} — прошлого замера не было";
        else
            HistoryCaption = $"Замер сохранён: {Path.GetFileName(savedPath)} — сравнение с прошлым замером от {FormatWhen(previous)}";
    }

    private static Dictionary<string, double> BuildPrevMap(BenchSnapshot? snapshot)
    {
        var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (snapshot is null) return map;
        foreach (var e in snapshot.Entries)
        {
            var name = e.Name ?? "";
            if (string.IsNullOrWhiteSpace(name)) continue;
            map[name] = e.Score;
        }
        return map;
    }

    private static string FormatWhen(BenchSnapshot snapshot)
    {
        return snapshot.SavedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture)
               ?? snapshot.FileName;
    }

    private static BenchmarkHistoryRow MakeRow(string name, double score, string unit, double? prev)
    {
        // InvariantCulture keeps the same dot decimals/comma grouping as the Results grid (WPF binding default).
        var culture = CultureInfo.InvariantCulture;
        var prevText = prev.HasValue ? prev.Value.ToString("N1", culture) : "—";

        string delta;
        if (!prev.HasValue || prev.Value <= 0)
        {
            delta = "—";
        }
        else
        {
            var pct = (score - prev.Value) / prev.Value * 100.0;
            if (pct > 0.05)
                delta = "↑ +" + pct.ToString("0.0", culture) + " %";
            else if (pct < -0.05)
                delta = "↓ " + pct.ToString("0.0", culture) + " %";
            else
                delta = "—";
        }

        return new BenchmarkHistoryRow
        {
            Name = name,
            Score = score,
            ScoreText = score.ToString("N1", culture),
            Unit = unit,
            PrevScore = prev,
            PrevScoreText = prevText,
            DeltaText = delta
        };
    }
}
