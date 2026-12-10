using System.Globalization;

namespace SpaceTree.Core.Export;

/// <summary>The suggested file name for an export.</summary>
public static class ExportFileName
{
    // Also replaced off Windows, so a name is the same everywhere.
    private const string WindowsInvalid = "\\/:*?\"<>|";

    /// <summary>"{AppInfo.Name}-{label}-{yyyy-MM-dd}.csv"; the label is the Volume label, or the drive letter when it has none.</summary>
    public static string For(VolumeInfo volume, DateTime localNow)
    {
        ArgumentNullException.ThrowIfNull(volume);
        var label = string.IsNullOrWhiteSpace(volume.Label) ? volume.RootPath.TrimEnd('\\', '/').TrimEnd(':') : volume.Label;
        var name = $"{AppInfo.Name}-{label}-{localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.csv";
        foreach (var bad in Path.GetInvalidFileNameChars().Union(WindowsInvalid))
        {
            name = name.Replace(bad, '_');
        }

        return name;
    }
}
