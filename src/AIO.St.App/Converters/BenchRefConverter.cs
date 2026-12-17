using System.Globalization;
using System.Windows.Data;
using AIO.St.App.Services;

namespace AIO.St.App.Converters;

/// <summary>Shows "score / reference * 100 %" for a benchmark row (MultiBinding: Name + Score).</summary>
public sealed class BenchRefConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not string name || values[1] is not double score)
            return "—";
        var reference = BenchmarkReference.Get(name);
        if (reference is null || reference.Value <= 0) return "—";
        return (score / reference.Value * 100.0).ToString("0", CultureInfo.InvariantCulture) + " %";
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
