using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SpaceTree.App;

/// <summary>Turns a row's Level into a left margin of 16 px per level.</summary>
public sealed class LevelToIndentConverter : IValueConverter
{
    private const double IndentPerLevel = 16;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        new Thickness(value is int level ? level * IndentPerLevel : 0, 0, 0, 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
