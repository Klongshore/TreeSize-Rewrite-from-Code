using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpaceTree.Scanners;

/// <summary>Raw Volume access used by <see cref="NtfsVolumeReader"/>.</summary>
internal static partial class NativeMethods
{
    public const uint GENERIC_READ = 0x80000000;
    public const uint FSCTL_GET_NTFS_VOLUME_DATA = 0x00090064;
    public const uint FSCTL_QUERY_USN_JOURNAL = 0x000900F4;
    public const uint FSCTL_READ_USN_JOURNAL = 0x000900BB;
    public const uint FSCTL_GET_NTFS_FILE_RECORD = 0x00090068;
    public const int ERROR_HANDLE_EOF = 38;
    public const int ERROR_JOURNAL_ENTRY_DELETED = 1181;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_JOURNAL_DELETE_IN_PROGRESS = 1178;
    public const int ERROR_JOURNAL_NOT_ACTIVE = 1179;

    /// <summary>sizeof(NTFS_VOLUME_DATA_BUFFER), winioctl.h.</summary>
    public const int NtfsVolumeDataLength = 96;

    /// <summary>sizeof(USN_JOURNAL_DATA_V0), winioctl.h.</summary>
    public const int UsnJournalDataV0Length = 56;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool DeviceIoControl(
        SafeFileHandle device, uint ioControlCode, void* inBuffer, uint inBufferSize, void* outBuffer, uint outBufferSize, out uint bytesReturned, nint overlapped);
}
