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

/// <summary>One selectable benchmark test on the page (checkbox).</summary>
public partial class BenchmarkItemOption : ObservableObject
{
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";

    [ObservableProperty]
    private bool _isChecked = true;
}

public partial class BenchmarkViewModel : ObservableObject
{
    public ObservableCollection<BenchmarkResult> Results { get; } = new();
    public ObservableCollection<BenchmarkHistoryRow> HistoryRows { get; } = new();

    /// <summary>All individual tests that can be run separately; all checked by default.</summary>
    public ObservableCollection<BenchmarkItemOption> BenchItems { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    private bool _isRunning;

    [ObservableProperty] private string _status = string.Empty;

    [ObservableProperty] private string _historyCaption = string.Empty;

    private string? _statusKey;
    private object[]? _statusArgs;
    private string? _historyKey;
    private object[]? _historyArgs;

    public BenchmarkViewModel()
    {
        foreach (var t in BenchmarkRunner.Catalog)
            BenchItems.Add(new BenchmarkItemOption { Key = t.Key, Title = t.ShortTitle, IsChecked = true });
        SetStatus("common_ready");
        LoadLatestSaved();
        Loc.Instance.PropertyChanged += (_, _) => OnLanguageChanged();
    }

    private void SetStatus(string key, params object[] args)
    {
        _statusKey = key;
        _statusArgs = args;
        Status = args.Length == 0 ? Loc.Instance[key] : string.Format(Loc.Instance[key], args);
    }

    private void SetHistoryCaption(string key, params object[] args)
    {
        _historyKey = key;
        _historyArgs = args;
        HistoryCaption = args.Length == 0 ? Loc.Instance[key] : string.Format(Loc.Instance[key], args);
    }

    private void OnLanguageChanged()
    {
        if (_historyKey is not null)
            HistoryCaption = _historyArgs is { Length: > 0 } ha
                ? string.Format(Loc.Instance[_historyKey], ha)
                : Loc.Instance[_historyKey];
        if (_statusKey is not null)
            Status = _statusArgs is { Length: > 0 } sa
                ? string.Format(Loc.Instance[_statusKey], sa)
                : Loc.Instance[_statusKey];
    }

    private bool CanRun() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (IsRunning) return;

        var keys = BenchItems.Where(b => b.IsChecked).Select(b => b.Key).ToList();
        if (keys.Count == 0)
        {
            // Literal Russian text on purpose: no new localization keys (AppStrings is shared).
            _statusKey = null;
            _statusArgs = null;
            Status = "Отметьте хотя бы один тест";
            return;
        }

        IsRunning = true;
        SetStatus("bench_running");
        Results.Clear();

        try
        {
            var progress = new Progress<string>(_ => { });
            var list = await Task.Run(() => BenchmarkRunner.RunSelected(keys, progress));
            foreach (var r in list) Results.Add(r);
            AppState.AddBenchmarks(list);
            UpdateHistoryAfterRun(list);
            SetStatus("bench_done");
        }
        catch (Exception ex)
        {
            SetStatus("bench_error", ex.Message);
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
            SetHistoryCaption("bench_hist_empty");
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
            ? FormatHistory("bench_hist_latest_no_prev", when)
            : FormatHistory("bench_hist_latest_prev", when, FormatWhen(previous));
        _historyKey = previous is null ? "bench_hist_latest_no_prev" : "bench_hist_latest_prev";
        _historyArgs = previous is null ? new object[] { when } : new object[] { when, FormatWhen(previous) };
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
            SetHistoryCaption("bench_hist_save_error", saveError);
        else if (previous is null)
            SetHistoryCaption("bench_hist_saved_no_prev", Path.GetFileName(savedPath ?? string.Empty));
        else
            SetHistoryCaption("bench_hist_saved_prev", Path.GetFileName(savedPath ?? string.Empty), FormatWhen(previous));
    }

    private static string FormatHistory(string key, params object[] args) =>
        args.Length == 0 ? Loc.Instance[key] : string.Format(Loc.Instance[key], args);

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
            // Memory Latency is measured in ns: lower is better, so the arrow meaning is inverted.
            bool lowerIsBetter = name.IndexOf("Latency", StringComparison.OrdinalIgnoreCase) >= 0;
            if (Math.Abs(pct) <= 0.05)
            {
                delta = "—";
            }
            else if (lowerIsBetter)
            {
                if (pct < 0)
                    delta = "↑ +" + (-pct).ToString("0.0", culture) + " %";
                else
                    delta = "↓ -" + pct.ToString("0.0", culture) + " %";
            }
            else
            {
                if (pct > 0)
                    delta = "↑ +" + pct.ToString("0.0", culture) + " %";
                else
                    delta = "↓ " + pct.ToString("0.0", culture) + " %";
            }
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
