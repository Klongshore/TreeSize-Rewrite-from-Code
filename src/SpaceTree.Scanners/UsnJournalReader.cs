using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SpaceTree.Core;
using static SpaceTree.Scanners.NativeMethods;

namespace SpaceTree.Scanners;

/// <summary>Reads an NTFS Volume's change journal (USN journal) through an open Volume handle. Never creates a journal.</summary>
internal sealed class UsnJournalReader(SafeFileHandle volume)
{
    private const int BufferLength = 64 * 1024;

    /// <summary>sizeof(READ_USN_JOURNAL_DATA_V0).</summary>
    private const int ReadInputLength = 40;

    /// <summary>The first 8 bytes of every output buffer: the USN to continue from.</summary>
    private const int NextUsnLength = 8;

    private const uint ReasonFileCreate = 0x00000100;

    /// <summary>USN_RECORD_V2 is 0x3C bytes before the file name.</summary>
    private const int RecordV2HeaderLength = 0x3C;

    /// <summary><c>FSCTL_QUERY_USN_JOURNAL</c>.</summary>
    /// <returns>Null when the Volume has no active journal (or it is being deleted).</returns>
    public unsafe JournalInfo? Query()
    {
        var output = stackalloc byte[UsnJournalDataV0Length];
        if (!DeviceIoControl(volume, FSCTL_QUERY_USN_JOURNAL, null, 0, output, UsnJournalDataV0Length, out _, 0))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error is ERROR_JOURNAL_NOT_ACTIVE or ERROR_JOURNAL_DELETE_IN_PROGRESS)
            {
                return null;
            }

            throw NtfsVolumeReader.ToException(error, "Can't query the change journal");
        }

        // USN_JOURNAL_DATA_V0: UsnJournalID at 0, FirstUsn at 8, NextUsn at 16.
        var journal = new ReadOnlySpan<byte>(output, UsnJournalDataV0Length);
        return new JournalInfo(
            BinaryPrimitives.ReadUInt64LittleEndian(journal),
            BinaryPrimitives.ReadInt64LittleEndian(journal[8..]),
            BinaryPrimitives.ReadInt64LittleEndian(journal[16..]));
    }

    /// <summary>
    /// <c>FSCTL_READ_USN_JOURNAL</c> from <paramref name="from"/> until a record's USN reaches <paramref name="untilUsn"/>:
    /// the distinct file references with a record in that range.
    /// </summary>
    /// <returns>Null when the journal no longer holds the start USN (<c>ERROR_JOURNAL_ENTRY_DELETED</c>: it overflowed).</returns>
    public unsafe JournalChanges? ReadChanges(JournalPosition from, long untilUsn)
    {
        var buffer = new byte[BufferLength];
        var input = stackalloc byte[ReadInputLength];
        var fileIds = new List<ulong>();
        var seen = new HashSet<ulong>();
        var created = new HashSet<ulong>();
        var parents = new List<ulong>();
        var seenParents = new HashSet<ulong>();
        var start = from.NextUsn;
        fixed (byte* output = buffer)
        {
            while (start < untilUsn)
            {
                // READ_USN_JOURNAL_DATA_V0: StartUsn, ReasonMask, ReturnOnlyOnClose, Timeout, BytesToWaitFor, UsnJournalID.
                var request = new Span<byte>(input, ReadInputLength);
                request.Clear();
                BinaryPrimitives.WriteInt64LittleEndian(request, start);
                BinaryPrimitives.WriteUInt32LittleEndian(request[8..], 0xFFFFFFFF);
                BinaryPrimitives.WriteUInt64LittleEndian(request[32..], from.JournalId);

                if (!DeviceIoControl(volume, FSCTL_READ_USN_JOURNAL, input, ReadInputLength, output, BufferLength, out var returned, 0))
                {
                    var error = Marshal.GetLastPInvokeError();
                    if (error == ERROR_JOURNAL_ENTRY_DELETED)
                    {
                        return null;
                    }

                    if (error == ERROR_HANDLE_EOF)
                    {
                        break;
                    }

                    throw NtfsVolumeReader.ToException(error, "Can't read the change journal");
                }

                if (returned <= NextUsnLength)
                {
                    break;
                }

                var next = BinaryPrimitives.ReadInt64LittleEndian(buffer);
                if (!Collect(buffer.AsSpan(NextUsnLength, (int)returned - NextUsnLength), untilUsn, fileIds, seen, created, parents, seenParents))
                {
                    break;
                }

                if (next <= start)
                {
                    break;
                }

                start = next;
            }
        }

        return new JournalChanges(fileIds, created, parents);
    }

    /// <summary>Adds the files of the <c>USN_RECORD_V2</c> entries in <paramref name="records"/>.</summary>
    /// <returns>False once a record at or past <paramref name="untilUsn"/> is reached: there is nothing more to read.</returns>
    private static bool Collect(
        ReadOnlySpan<byte> records, long untilUsn, List<ulong> fileIds, HashSet<ulong> seen, HashSet<ulong> created, List<ulong> parents, HashSet<ulong> seenParents)
    {
        var position = 0;
        while (position + RecordV2HeaderLength <= records.Length)
        {
            var record = records[position..];
            var length = BinaryPrimitives.ReadUInt32LittleEndian(record);
            if (length < RecordV2HeaderLength || length > record.Length)
            {
                break;
            }

            // USN_RECORD_V2: RecordLength 0, MajorVersion 4, FileReferenceNumber 8, ParentFileReferenceNumber 0x10, Usn 0x18,
            // Reason 0x28, FileNameLength 0x38, FileNameOffset 0x3A. Records of other versions are skipped.
            if (BinaryPrimitives.ReadUInt16LittleEndian(record[4..]) == 2)
            {
                if (BinaryPrimitives.ReadInt64LittleEndian(record[0x18..]) >= untilUsn)
                {
                    return false;
                }

                var fileId = BinaryPrimitives.ReadUInt64LittleEndian(record[8..]);
                if (seen.Add(fileId))
                {
                    fileIds.Add(fileId);
                }

                var parentId = BinaryPrimitives.ReadUInt64LittleEndian(record[0x10..]);
                if (seenParents.Add(parentId))
                {
                    parents.Add(parentId);
                }

                if ((BinaryPrimitives.ReadUInt32LittleEndian(record[0x28..]) & ReasonFileCreate) != 0)
                {
                    created.Add(fileId);
                }
            }

            position += (int)length;
        }

        return true;
    }
}
