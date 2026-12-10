using System.Globalization;

namespace SpaceTree.Core;

/// <summary>Formats byte counts the way Explorer does: in 1024s, three significant digits, current culture.</summary>
public static class SizeFormatter
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB"];

    public static string Format(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes.ToString(CultureInfo.CurrentCulture) + " bytes";
        }

        double value = bytes;
        var unit = -1;
        do
        {
            value /= 1024;
            unit++;
        }
        while (value >= 1024 && unit < Units.Length - 1);

        var format = value < 10 ? "F2" : value < 100 ? "F1" : "F0";
        return value.ToString(format, CultureInfo.CurrentCulture) + " " + Units[unit];
    }
}
