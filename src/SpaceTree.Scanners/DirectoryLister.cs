using System.Buffers.Binary;
using System.Runtime.InteropServices;
using static SpaceTree.Scanners.NativeMethods;

namespace SpaceTree.Scanners;

/// <summary>One entry of a folder listing.</summary>
internal readonly record struct DirectoryEntry(
    string Name, uint Attributes, uint ReparseTag, long LogicalSize, long SizeOnDisk, DateTime LastModifiedUtc, ulong FileId)
{
    public bool IsFolder => (Attributes & FILE_ATTRIBUTE_DIRECTORY) != 0;

    /// <summary>A junction or symbolic link. Other reparse points (OneDrive, deduplication, ...) are ordinary Items.</summary>
    public bool IsLink =>
        (Attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0
        && ReparseTag is IO_REPARSE_TAG_MOUNT_POINT or IO_REPARSE_TAG_SYMLINK;
}

/// <summary>
/// Lists folders with <c>GetFileInformationByHandleEx</c>, falling back to <c>FindFirstFileExW</c> where the
/// file system doesn't support it. One instance per Scan; not thread-safe (it reuses one 64 KB buffer).
/// </summary>
internal sealed class DirectoryLister(string scanRootPath)
{
    private const int BufferSize = 64 * 1024;

    // FILE_ID_BOTH_DIR_INFO field offsets (winbase.h).
    private const int NextEntryOffsetAt = 0;
    private const int LastWriteTimeAt = 24;
    private const int EndOfFileAt = 40;
    private const int AllocationSizeAt = 48;
    private const int FileAttributesAt = 56;
    private const int FileNameLengthAt = 60;
    private const int EaSizeAt = 64; // holds the reparse tag when the reparse-point attribute is set
    private const int FileIdAt = 96;
    private const int FileNameAt = 104;

    // FILE_BASIC_INFO (winbase.h).
    private const int FileBasicInfoLength = 40;
    private const int LastWriteTimeInBasicInfoAt = 16;

    private readonly byte[] _buffer = new byte[BufferSize];
    private long? _clusterSize;

    /// <summary>Adds the folder's entries (without "." and "..") to <paramref name="entries"/>.</summary>
    /// <param name="lastWriteUtc">
    /// The folder's own last write time, read from the folder itself; null when it can't be read. The time in the
    /// parent's listing can be stale: NTFS updates that copy lazily.
    /// </param>
    /// <returns>0 on success, otherwise the Win32 error that stopped the listing.</returns>
    public int List(string folderPath, List<DirectoryEntry> entries, out DateTime? lastWriteUtc)
    {
        lastWriteUtc = null;
        using var handle = CreateFile(
            ToExtendedPath(folderPath),
            FILE_LIST_DIRECTORY | FILE_READ_ATTRIBUTES,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            0,
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS,
            0);
        if (handle.IsInvalid)
        {
            return Marshal.GetLastPInvokeError();
        }

        lastWriteUtc = ReadLastWriteTime(handle);
        var error = ListByHandle(handle, entries);
        // Some network and FAT drives reject the by-handle listing; ERROR_INVALID_FUNCTION and
        // ERROR_INVALID_LEVEL come from redirectors and third-party file systems that do the same.
        if (error is ERROR_INVALID_PARAMETER or ERROR_NOT_SUPPORTED or ERROR_INVALID_FUNCTION or ERROR_INVALID_LEVEL)
        {
            entries.Clear();
            error = ListByFind(folderPath, entries);
        }

        return error;
    }

    /// <summary>Adds the <c>\\?\</c> prefix so paths longer than 260 characters work.</summary>
    internal static string ToExtendedPath(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\.\", StringComparison.Ordinal) ? @"\\?\" + path[4..]
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..]
        : @"\\?\" + path;

    private static unsafe DateTime? ReadLastWriteTime(Microsoft.Win32.SafeHandles.SafeFileHandle handle)
    {
        var info = stackalloc byte[FileBasicInfoLength];
        return GetFileInformationByHandleEx(handle, FileBasicInfo, info, FileBasicInfoLength)
            ? FromFileTime(BinaryPrimitives.ReadInt64LittleEndian(new ReadOnlySpan<byte>(info + LastWriteTimeInBasicInfoAt, 8)))
            : null;
    }

    private unsafe int ListByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, List<DirectoryEntry> entries)
    {
        var infoClass = FileIdBothDirectoryRestartInfo;
        while (true)
        {
            fixed (byte* buffer = _buffer)
            {
                if (!GetFileInformationByHandleEx(handle, infoClass, buffer, BufferSize))
                {
                    var error = Marshal.GetLastPInvokeError();
                    return error == ERROR_NO_MORE_FILES ? 0 : error;
                }
            }

            infoClass = FileIdBothDirectoryInfo;
            ReadEntries(_buffer, entries);
        }
    }

    private static void ReadEntries(ReadOnlySpan<byte> buffer, List<DirectoryEntry> entries)
    {
        var offset = 0;
        while (true)
        {
            var entry = buffer[offset..];
            var nameBytes = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[FileNameLengthAt..]);
            var name = new string(MemoryMarshal.Cast<byte, char>(entry.Slice(FileNameAt, nameBytes)));
            if (name is not "." and not "..")
            {
                entries.Add(new DirectoryEntry(
                    name,
                    BinaryPrimitives.ReadUInt32LittleEndian(entry[FileAttributesAt..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(entry[EaSizeAt..]),
                    BinaryPrimitives.ReadInt64LittleEndian(entry[EndOfFileAt..]),
                    BinaryPrimitives.ReadInt64LittleEndian(entry[AllocationSizeAt..]),
                    FromFileTime(BinaryPrimitives.ReadInt64LittleEndian(entry[LastWriteTimeAt..])),
                    BinaryPrimitives.ReadUInt64LittleEndian(entry[FileIdAt..])));
            }

            var next = BinaryPrimitives.ReadUInt32LittleEndian(entry[NextEntryOffsetAt..]);
            if (next == 0)
            {
                return;
            }

            offset += (int)next;
        }
    }

    private unsafe int ListByFind(string folderPath, List<DirectoryEntry> entries)
    {
        using var find = FindFirstFileEx(
            ToExtendedPath(Path.Join(folderPath, "*")),
            FindExInfoBasic,
            out var data,
            FindExSearchNameMatch,
            0,
            FIND_FIRST_EX_LARGE_FETCH);
        if (find.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            return error == ERROR_FILE_NOT_FOUND ? 0 : error;
        }

        var clusterSize = GetClusterSize();
        do
        {
            var name = new string(data.FileName);
            if (name is "." or "..")
            {
                continue;
            }

            var logicalSize = (long)((ulong)data.FileSizeHigh << 32 | data.FileSizeLow);
            entries.Add(new DirectoryEntry(
                name,
                data.FileAttributes,
                ReparseTag: data.Reserved0,
                logicalSize,
                RoundUp(logicalSize, clusterSize),
                FromFileTime((long)((ulong)data.LastWriteTimeHigh << 32 | data.LastWriteTimeLow)),
                FileId: 0));
        }
        while (FindNextFile(find, out data));

        var lastError = Marshal.GetLastPInvokeError();
        return lastError == ERROR_NO_MORE_FILES ? 0 : lastError;
    }

    /// <summary>Bytes per cluster of the Scan Root's Volume, looked up once per Scan; 0 when unknown.</summary>
    private long GetClusterSize()
    {
        if (_clusterSize is null)
        {
            var volumeRoot = Path.GetPathRoot(scanRootPath) ?? scanRootPath;
            if (!volumeRoot.EndsWith('\\'))
            {
                volumeRoot += '\\';
            }

            _clusterSize = GetDiskFreeSpace(volumeRoot, out var sectorsPerCluster, out var bytesPerSector, out _, out _)
                ? (long)sectorsPerCluster * bytesPerSector
                : 0;
        }

        return _clusterSize.Value;
    }

    private static long RoundUp(long size, long clusterSize) =>
        clusterSize <= 0 ? size : (size + clusterSize - 1) / clusterSize * clusterSize;

    private static DateTime FromFileTime(long fileTime) =>
        fileTime is >= 0 and <= 2650467743999999999 ? DateTime.FromFileTimeUtc(fileTime) : DateTime.MinValue;
}
