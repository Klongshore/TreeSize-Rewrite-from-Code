using System.Security.Principal;
using SpaceTree.Core;

namespace SpaceTree.Scanners;

/// <summary>Picks the Fast Scan where it can run, the Walk Scan everywhere else. Temporary: #29 moves this choice into Core.</summary>
public static class ScannerChoice
{
    /// <summary>
    /// A <see cref="FastScanner"/> when running as administrator on a local NTFS Volume with a drive letter, otherwise a
    /// <see cref="WalkScanner"/>. Choosing never touches the Volume.
    /// </summary>
    public static IScanner For(VolumeInfo volume, bool isAdministrator)
    {
        ArgumentNullException.ThrowIfNull(volume);
        return isAdministrator
            && volume.Kind is VolumeKind.Fixed or VolumeKind.Removable
            && string.Equals(volume.FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase)
            && NtfsVolumeReader.DevicePath(volume.RootPath) is not null
            ? new FastScanner()
            : new WalkScanner();
    }

    /// <summary>True when this process runs elevated as an administrator.</summary>
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
