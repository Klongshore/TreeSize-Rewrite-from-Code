using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SpaceTree.App;

/// <summary>Turns a #RRGGBB string into a frozen brush; one brush per colour is kept and reused.</summary>
public sealed class HexToBrushConverter : IValueConverter
{
    private static readonly Dictionary<string, SolidColorBrush> Brushes = [];

    public static SolidColorBrush BrushFor(string hex)
    {
        if (!Brushes.TryGetValue(hex, out var brush))
        {
            brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            Brushes[hex] = brush;
        }

        return brush;
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string hex ? BrushFor(hex) : System.Windows.DependencyProperty.UnsetValue;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
