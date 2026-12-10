using System.Globalization;
using System.Windows.Data;

namespace SpaceTree.App;

/// <summary>
/// Width of the size bar: a row's PercentOfParent (first value) times the available width (second value),
/// clamped to 0–100 % so a hard link counted elsewhere can't overflow the cell.
/// </summary>
public sealed class PercentToWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [double percent, double width] && !double.IsNaN(percent) && width > 0
            ? Math.Clamp(percent, 0, 100) / 100 * width
            : 0.0;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
