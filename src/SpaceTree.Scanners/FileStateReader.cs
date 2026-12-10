using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SpaceTree.Core;
using SpaceTree.Core.Ntfs;
using static SpaceTree.Scanners.NativeMethods;

namespace SpaceTree.Scanners;

/// <summary>
/// Reads the current state of files by file reference with <c>FSCTL_GET_NTFS_FILE_RECORD</c>, for a Catch-up. The Volume's
/// <c>$MFT</c> is never read directly, so this also works while the MFT is fragmented or busy.
/// </summary>
internal sealed class FileStateReader(SafeFileHandle volume, NtfsVolumeData data)
{
    /// <summary>NTFS_FILE_RECORD_OUTPUT_BUFFER: FileReferenceNumber (8), FileRecordLength (4), then the record.</summary>
    private const int OutputHeaderLength = 12;

    /// <summary>The most extension records read for one file: a corrupt attribute list can't loop for long.</summary>
    private const int MaxExtensionRecords = 1024;

    /// <summary>Whether the last record read still had its update sequence number in the sector ends; null before the first read.</summary>
    public bool? LastRecordNeededFixups { get; private set; }

    private readonly byte[] _buffer = new byte[OutputHeaderLength + data.BytesPerFileRecordSegment];

    /// <returns>One state per file reference, in the same order.</returns>
    /// <exception cref="InvalidDataException">A record can't be parsed, or a file's attribute list can't be read.</exception>
    public IReadOnlyList<FileState> Read(IReadOnlyList<ulong> fileIds)
    {
        var states = new List<FileState>(fileIds.Count);
        foreach (var fileId in fileIds)
        {
            states.Add(Read(fileId));
        }

        return states;
    }

    private FileState Read(ulong fileId)
    {
        // The call returns the nearest in-use record at or below the one asked for: FileStateFactory checks that the
        // record number and the sequence number are the ones in the reference, and a file that no longer exists isn't.
        if (ReadRecord(fileId) is not { } record
            || !record.InUse
            || record.BaseRecordReference != 0
            || record.SequenceNumber != (ushort)(fileId >> 48))
        {
            return FileStateFactory.Missing(fileId);
        }

        if (record.AttributeListIsNonResident)
        {
            // Too large to read here (a file with a huge number of fragments or streams): leave it to a full Scan.
            throw new InvalidDataException($"The attribute list of file {fileId:X} is non-resident.");
        }

        var extensions = new List<ParsedRecord>();
        foreach (var reference in record.ExtensionRecordReferences.Take(MaxExtensionRecords))
        {
            if (ReadRecord(reference) is { InUse: true } extension
                && extension.SequenceNumber == (ushort)(reference >> 48)
                && (extension.BaseRecordReference & MftRecordParser.RecordNumberMask) == (fileId & MftRecordParser.RecordNumberMask))
            {
                extensions.Add(extension);
            }
        }

        return FileStateFactory.Create(fileId, record, extensions);
    }

    /// <summary>The parsed record with the number of <paramref name="reference"/>; null when there is none.</summary>
    private unsafe ParsedRecord? ReadRecord(ulong reference)
    {
        var number = reference & MftRecordParser.RecordNumberMask;
        var input = reference;  // NTFS_FILE_RECORD_INPUT_BUFFER: the file reference number
        fixed (byte* output = _buffer)
        {
            if (!DeviceIoControl(volume, FSCTL_GET_NTFS_FILE_RECORD, &input, sizeof(ulong), output, (uint)_buffer.Length, out _, 0))
            {
                var error = Marshal.GetLastPInvokeError();

                // No such record (past the end of the MFT, or a sequence number that doesn't match): the file is gone.
                if (error is ERROR_FILE_NOT_FOUND or ERROR_INVALID_PARAMETER or ERROR_HANDLE_EOF)
                {
                    return null;
                }

                throw NtfsVolumeReader.ToException(error, $"Can't read the MFT record of file {reference:X}");
            }
        }

        if ((BinaryPrimitives.ReadUInt64LittleEndian(_buffer) & MftRecordParser.RecordNumberMask) != number)
        {
            return null;
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(_buffer.AsSpan(8));
        if (length > data.BytesPerFileRecordSegment)
        {
            throw new InvalidDataException($"MFT record {number} is {length} bytes long.");
        }

        var bytes = _buffer.AsSpan(OutputHeaderLength, (int)length);

        // Confirmed on the CI test VHDX (NtfsFixtureCatchUpTests logs it): FSCTL_GET_NTFS_FILE_RECORD returns the record with
        // the update-sequence fixups already applied, so the sector ends hold real data, not the update sequence number.
        // That isn't documented, so each record is still checked: fixups are applied only when every sector end holds the
        // update sequence number, as in a record read straight from disk.
        var needsFixups = MftRecordParser.NeedsFixups(bytes, MftRecordParser.UpdateSequenceStride);
        LastRecordNeededFixups = needsFixups;
        if (!MftRecordParser.TryParse(bytes, MftRecordParser.UpdateSequenceStride, number, fixupsApplied: !needsFixups, out var record))
        {
            throw new InvalidDataException($"MFT record {number} can't be parsed.");
        }

        return record;
    }
}
