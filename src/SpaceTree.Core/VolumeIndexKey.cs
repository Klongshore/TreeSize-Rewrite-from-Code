using System.Globalization;

namespace SpaceTree.Core;

/// <summary>
/// Builds a Volume's IndexKey from what the Volume says about itself, never from its drive letter,
/// so the same USB stick keeps its Index when it comes back under another letter.
/// </summary>
public static class VolumeIndexKey
{
    /// <summary>"{FileSystem}-{serial:X}", e.g. "NTFS-1A2B3C4D".</summary>
    public static string Format(string fileSystem, ulong serial) =>
        string.Create(CultureInfo.InvariantCulture, $"{fileSystem}-{serial:X}");
}
