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
            return bytes.ToString(CultureInfo.CurrentCulture) + (bytes == 1 ? " byte" : " bytes");
        }

        double value = bytes / 1024.0;
        var unit = 0;
        while (true)
        {
            // Choose decimals from the rounded value, so 9.995 shows as "10.0", not "10.00".
            var decimals = value < 10 ? 2 : value < 100 ? 1 : 0;
            var rounded = Math.Round(value, decimals);
            if (decimals == 2 && rounded >= 10 || decimals == 1 && rounded >= 100)
            {
                rounded = Math.Round(value, --decimals);
            }

            // 1023.9 KB rounds to 1024 KB, which is shown as 1.00 MB.
            if (rounded >= 1024 && unit < Units.Length - 1)
            {
                value /= 1024;
                unit++;
                continue;
            }

            return rounded.ToString("F" + decimals, CultureInfo.CurrentCulture) + " " + Units[unit];
        }
    }
}
