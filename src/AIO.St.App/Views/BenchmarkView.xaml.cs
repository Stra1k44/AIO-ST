using System.ComponentModel;
using System.Windows.Controls;
using AIO.St.App.Localization;

namespace AIO.St.App.Views;

public partial class BenchmarkView : UserControl
{
    private static readonly string[] HeaderKeys =
    {
        "bench_name", "bench_score", "bench_unit", "bench_ref", "bench_details"
    };

    public BenchmarkView()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyHeaders();
        Unloaded += (_, _) => Loc.Instance.PropertyChanged -= OnLocChanged;
        Loc.Instance.PropertyChanged += OnLocChanged;
    }

    private void OnLocChanged(object? sender, PropertyChangedEventArgs e) => ApplyHeaders();

    private void ApplyHeaders()
    {
        try
        {
            for (int i = 0; i < ResultsGrid.Columns.Count && i < HeaderKeys.Length; i++)
                ResultsGrid.Columns[i].Header = Loc.Instance[HeaderKeys[i]];
        }
        catch { }
    }
}
