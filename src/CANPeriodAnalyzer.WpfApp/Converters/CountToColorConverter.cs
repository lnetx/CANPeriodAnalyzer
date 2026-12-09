using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace CANPeriodAnalyzer.WpfApp.Converters;

/// <summary>超差数 → 颜色：0 绿色，&gt;0 橙红。</summary>
public sealed class CountToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int count)
        {
            return count > 0 ? Brushes.OrangeRed : Brushes.ForestGreen;
        }

        return Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
