using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SpaceTree.Core;
using SpaceTree.Core.Ntfs;
using static SpaceTree.Scanners.NativeMethods;

namespace SpaceTree.Scanners;

/// <summary>
/// Opens an NTFS Volume (<c>\\.\X:</c>) for raw, sector-aligned reads. Needs administrator rights.
/// Reads may run on several threads at once.
/// </summary>
public sealed class NtfsVolumeReader : INtfsVolume, IDisposable
{
    private readonly SafeFileHandle _handle;

    private NtfsVolumeReader(SafeFileHandle handle, NtfsVolumeData data)
    {
        _handle = handle;
        Data = data;
    }

    public NtfsVolumeData Data { get; }

    /// <summary>Opens the Volume whose root is <paramref name="volumeRootPath"/> (a drive letter root such as <c>T:\</c>).</summary>
    /// <exception cref="ArgumentException">The path is not a drive letter root.</exception>
    /// <exception cref="UnauthorizedAccessException">Not running as administrator.</exception>
    /// <exception cref="IOException">The Volume can't be opened or is not NTFS.</exception>
    public static NtfsVolumeReader Open(string volumeRootPath)
    {
        var devicePath = DevicePath(volumeRootPath)
            ?? throw new ArgumentException($"{volumeRootPath} is not a drive letter root.", nameof(volumeRootPath));
        var handle = CreateFile(devicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw ToException(error, $"Can't open {devicePath}");
        }

        try
        {
            return new NtfsVolumeReader(handle, QueryVolumeData(handle, devicePath));
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary><c>\\.\X:</c> for a drive letter root such as <c>X:\</c>; null for anything else.</summary>
    internal static string? DevicePath(string volumeRootPath) =>
        volumeRootPath.Length is 2 or 3 && char.IsAsciiLetter(volumeRootPath[0]) && volumeRootPath[1] == ':'
            && (volumeRootPath.Length == 2 || volumeRootPath[2] == '\\')
            ? $@"\\.\{char.ToUpperInvariant(volumeRootPath[0])}:"
            : null;

    /// <summary>The change journal's ID and next USN; null when the Volume has no active journal (one is never created).</summary>
    public unsafe JournalPosition? QueryJournal()
    {
        var output = stackalloc byte[UsnJournalDataV0Length];
        if (!DeviceIoControl(_handle, FSCTL_QUERY_USN_JOURNAL, null, 0, output, UsnJournalDataV0Length, out _, 0))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error is ERROR_JOURNAL_NOT_ACTIVE or ERROR_JOURNAL_DELETE_IN_PROGRESS)
            {
                return null;
            }

            throw ToException(error, "Can't query the change journal");
        }

        // USN_JOURNAL_DATA_V0: UsnJournalID at 0, FirstUsn at 8, NextUsn at 16.
        var journal = new ReadOnlySpan<byte>(output, UsnJournalDataV0Length);
        return new JournalPosition(BinaryPrimitives.ReadUInt64LittleEndian(journal), BinaryPrimitives.ReadInt64LittleEndian(journal[16..]));
    }

    public void Read(long offset, Span<byte> destination)
    {
        while (!destination.IsEmpty)
        {
            var read = RandomAccess.Read(_handle, destination, offset);
            if (read <= 0)
            {
                throw new IOException($"The Volume ended at byte {offset}.");
            }

            destination = destination[read..];
            offset += read;
        }
    }

    public void Dispose() => _handle.Dispose();

    private static unsafe NtfsVolumeData QueryVolumeData(SafeFileHandle handle, string devicePath)
    {
        var output = stackalloc byte[NtfsVolumeDataLength];
        if (!DeviceIoControl(handle, FSCTL_GET_NTFS_VOLUME_DATA, null, 0, output, NtfsVolumeDataLength, out _, 0))
        {
            throw ToException(Marshal.GetLastPInvokeError(), $"{devicePath} is not an NTFS Volume");
        }

        // NTFS_VOLUME_DATA_BUFFER field offsets (winioctl.h).
        var data = new ReadOnlySpan<byte>(output, NtfsVolumeDataLength);
        return new NtfsVolumeData(
            BytesPerSector: (int)BinaryPrimitives.ReadUInt32LittleEndian(data[40..]),
            BytesPerCluster: (int)BinaryPrimitives.ReadUInt32LittleEndian(data[44..]),
            BytesPerFileRecordSegment: (int)BinaryPrimitives.ReadUInt32LittleEndian(data[48..]),
            MftStartLcn: BinaryPrimitives.ReadInt64LittleEndian(data[64..]),
            MftValidDataLength: BinaryPrimitives.ReadInt64LittleEndian(data[56..]),
            VolumeSerialNumber: BinaryPrimitives.ReadUInt64LittleEndian(data));
    }

    private static Exception ToException(int error, string message)
    {
        var inner = new Win32Exception(error);
        return error == ERROR_ACCESS_DENIED
            ? new UnauthorizedAccessException($"{message}: {inner.Message}", inner)
            : new IOException($"{message}: {inner.Message}", inner);
    }
}
