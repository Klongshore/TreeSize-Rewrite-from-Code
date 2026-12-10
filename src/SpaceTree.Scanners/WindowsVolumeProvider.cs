using System.Runtime.InteropServices;
using SpaceTree.Core;

namespace SpaceTree.Scanners;

/// <summary>Lists this computer's ready Volumes and describes the Volume that holds a path.</summary>
public sealed class WindowsVolumeProvider : IVolumeProvider
{
    public IReadOnlyList<VolumeInfo> GetVolumes()
    {
        var volumes = new List<VolumeInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady)
                {
                    volumes.Add(Describe(drive.RootDirectory.FullName));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The drive went away or became unreadable between listing and asking: leave it out.
            }
        }

        return volumes;
    }

    public VolumeInfo GetVolumeFor(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);

        // GetVolumePathNameW finds Volumes mounted in a folder (e.g. "C:\Mounts\Data\"); Path.GetPathRoot would give "C:\".
        return Describe(GetVolumePathName(fullPath) ?? WithTrailingSeparator(Path.GetPathRoot(fullPath) ?? fullPath));
    }

    public static VolumeKind ToVolumeKind(DriveType type) => type switch
    {
        DriveType.Fixed => VolumeKind.Fixed,
        DriveType.Removable => VolumeKind.Removable,
        DriveType.Network => VolumeKind.Network,
        DriveType.CDRom => VolumeKind.CdRom,
        DriveType.Ram => VolumeKind.Ram,
        _ => VolumeKind.Unknown,
    };

    /// <summary>The Volume's label, or "Local Disk" for an unlabelled fixed drive, as Explorer shows it.</summary>
    public static string DisplayLabel(string label, VolumeKind kind) =>
        label.Length == 0 && kind == VolumeKind.Fixed ? "Local Disk" : label;

    /// <exception cref="IOException">The Volume isn't ready or can't be read.</exception>
    private static unsafe VolumeInfo Describe(string rootPath)
    {
        var kind = ToVolumeKind((DriveType)NativeMethods.GetDriveType(rootPath));

        var label = stackalloc char[NativeMethods.VolumeNameBufferLength];
        var fileSystem = stackalloc char[NativeMethods.VolumeNameBufferLength];
        if (!NativeMethods.GetVolumeInformation(
                rootPath, label, NativeMethods.VolumeNameBufferLength, out var serial, out _, out _, fileSystem, NativeMethods.VolumeNameBufferLength))
        {
            throw LastError(rootPath);
        }

        if (!NativeMethods.GetDiskFreeSpaceEx(rootPath, out var freeToCaller, out var total, out _))
        {
            throw LastError(rootPath);
        }

        var fileSystemName = new string(fileSystem);

        // IndexKey: "{FileSystem}-{32-bit serial:X}" from GetVolumeInformationW, on every file system including NTFS.
        // The 64-bit NTFS serial (FSCTL_GET_NTFS_VOLUME_DATA) is read through a handle to the raw Volume, which a
        // standard user can't open for reading, so preferring it when available would give the same Volume two keys
        // depending on whether SpaceTree runs as administrator. The 32-bit serial is the low half of the 64-bit one
        // and readable by everyone, so it is used always.
        // The Index (#26) is stored under this key: changing the format orphans every saved Index.
        return new VolumeInfo(
            rootPath,
            DisplayLabel(new string(label), kind),
            fileSystemName,
            kind,
            (long)total,
            (long)freeToCaller,
            VolumeIndexKey.Format(fileSystemName, serial));
    }

    private static unsafe string? GetVolumePathName(string fullPath)
    {
        // The Volume path can be longer than the input when the input goes through a junction, so allow the longest path.
        const int length = 32768;
        var buffer = new char[length];
        fixed (char* pointer = buffer)
        {
            return NativeMethods.GetVolumePathName(fullPath, pointer, length) ? new string(pointer) : null;
        }
    }

    /// <summary>GetVolumeInformationW needs the trailing backslash, which Path.GetPathRoot leaves off for UNC shares.</summary>
    private static string WithTrailingSeparator(string root) =>
        Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;

    private static IOException LastError(string rootPath)
    {
        var error = Marshal.GetLastPInvokeError();
        return new IOException($"Can't read Volume {rootPath}: {Marshal.GetPInvokeErrorMessage(error)}", error);
    }
}
