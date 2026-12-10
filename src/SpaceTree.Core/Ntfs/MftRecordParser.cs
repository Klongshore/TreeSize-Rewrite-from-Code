using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace SpaceTree.Core.Ntfs;

/// <summary>
/// Parses one raw NTFS Master File Table record into a <see cref="ParsedRecord"/>. Pure: no disk access,
/// no Windows APIs. Merging extension records into their base record is left to the caller.
/// </summary>
public static class MftRecordParser
{
    private const uint StandardInformation = 0x10;
    private const uint AttributeList = 0x20;
    private const uint FileName = 0x30;
    private const uint Data = 0x80;
    private const uint ReparsePoint = 0xC0;
    private const uint EndMarker = 0xFFFFFFFF;

    private const ushort CompressedFlag = 0x0001;
    private const ushort SparseFlag = 0x8000;
    private const byte DosNamespace = 2;

    private const int StackCopyLimit = 4096;
    private const int AttributeHeaderLength = 0x10;
    private const int ResidentHeaderLength = 0x18;
    private const int NonResidentHeaderLength = 0x40;
    private const int CompressedHeaderLength = 0x48;

    /// <summary>
    /// The update-sequence stride NTFS uses for MFT records: 512 bytes, whatever the disk's physical sector size
    /// (a 4096-byte record on a 4Kn disk still has 8 fixups). Pass this, not <c>BytesPerSector</c>, to
    /// <see cref="TryParse"/>.
    /// </summary>
    public const int UpdateSequenceStride = 512;

    /// <summary>The low 48 bits of a file reference: the record number.</summary>
    public const ulong RecordNumberMask = 0x0000_FFFF_FFFF_FFFF;

    /// <summary>
    /// Validates the <c>FILE</c> signature, applies the update-sequence fixups to a copy of
    /// <paramref name="record"/>, and reads the header and attributes.
    /// </summary>
    /// <param name="record">The record exactly as read from disk (BytesPerFileRecordSegment bytes).</param>
    /// <param name="updateSequenceStride">
    /// Normally <see cref="UpdateSequenceStride"/>. The last 2 bytes of every block of this size must hold the update
    /// sequence number, and the record must hold exactly (update sequence count − 1) such blocks.
    /// </param>
    /// <param name="recordNumber">The record's index in the MFT.</param>
    /// <param name="result">The parsed record; null when this returns false.</param>
    /// <returns>False for a bad signature, a failed fixup, or attributes that run past the record.</returns>
    public static bool TryParse(ReadOnlySpan<byte> record, int updateSequenceStride, ulong recordNumber, out ParsedRecord result) =>
        TryParse(record, updateSequenceStride, recordNumber, fixupsApplied: false, out result);

    /// <summary>
    /// True when the sector ends of <paramref name="record"/> still hold the update sequence number, so the fixups still
    /// have to be applied (a record read straight from disk). False for a record whose fixups were already applied.
    /// </summary>
    public static bool NeedsFixups(ReadOnlySpan<byte> record, int updateSequenceStride)
    {
        if (record.Length < 0x30 || !record.StartsWith("FILE"u8) || updateSequenceStride < 2)
        {
            return false;
        }

        int offset = BinaryPrimitives.ReadUInt16LittleEndian(record[0x04..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(record[0x06..]);
        if (count < 2 || offset + (2 * count) > record.Length || (count - 1L) * updateSequenceStride != record.Length)
        {
            return false;
        }

        var updateSequenceNumber = record.Slice(offset, 2);
        for (var sector = 0; sector < count - 1; sector++)
        {
            if (!record.Slice(((sector + 1) * updateSequenceStride) - 2, 2).SequenceEqual(updateSequenceNumber))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>As <see cref="TryParse(ReadOnlySpan{byte}, int, ulong, out ParsedRecord)"/>, for a record whose fixups were already applied when <paramref name="fixupsApplied"/> is set.</summary>
    public static bool TryParse(ReadOnlySpan<byte> record, int updateSequenceStride, ulong recordNumber, bool fixupsApplied, out ParsedRecord result)
    {
        result = null!;
        if (record.Length < 0x30 || !record.StartsWith("FILE"u8) || updateSequenceStride < 2)
        {
            return false;
        }

        var copy = record.Length <= StackCopyLimit ? stackalloc byte[record.Length] : new byte[record.Length];
        record.CopyTo(copy);
        if (!fixupsApplied && !TryApplyFixups(copy, updateSequenceStride))
        {
            return false;
        }

        var flags = BinaryPrimitives.ReadUInt16LittleEndian(copy[0x16..]);
        var baseRecordReference = BinaryPrimitives.ReadUInt64LittleEndian(copy[0x20..]);
        var builder = new RecordBuilder(recordNumber)
        {
            // $MFT itself, or one of its extension records: their $DATA runs locate the MFT.
            DescribesMft = recordNumber == 0 || (baseRecordReference != 0 && (baseRecordReference & RecordNumberMask) == 0),
        };
        if (!TryReadAttributes(copy, recordNumber, builder))
        {
            return false;
        }

        result = builder.Build(
            sequenceNumber: BinaryPrimitives.ReadUInt16LittleEndian(copy[0x10..]),
            inUse: (flags & 0x1) != 0,
            isDirectory: (flags & 0x2) != 0,
            baseRecordReference: baseRecordReference);
        return true;
    }

    private static bool TryApplyFixups(Span<byte> record, int updateSequenceStride)
    {
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(record[0x04..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(record[0x06..]);
        if (count < 2 || offset + (2 * count) > record.Length || (count - 1L) * updateSequenceStride != record.Length)
        {
            return false;
        }

        var updateSequenceNumber = record.Slice(offset, 2);
        for (var sector = 0; sector < count - 1; sector++)
        {
            var sectorEnd = record.Slice(((sector + 1) * updateSequenceStride) - 2, 2);
            if (!sectorEnd.SequenceEqual(updateSequenceNumber))
            {
                return false;
            }

            record.Slice(offset + 2 + (2 * sector), 2).CopyTo(sectorEnd);
        }

        return true;
    }

    private static bool TryReadAttributes(ReadOnlySpan<byte> record, ulong recordNumber, RecordBuilder builder)
    {
        int position = BinaryPrimitives.ReadUInt16LittleEndian(record[0x14..]);
        while (true)
        {
            if (position + 4 > record.Length)
            {
                return false;
            }

            var type = BinaryPrimitives.ReadUInt32LittleEndian(record[position..]);
            if (type == EndMarker)
            {
                return true;
            }

            if (position + AttributeHeaderLength > record.Length)
            {
                return false;
            }

            var length = BinaryPrimitives.ReadUInt32LittleEndian(record[(position + 4)..]);
            if (length == 0)
            {
                return true;
            }

            if (length < AttributeHeaderLength || length > (uint)(record.Length - position))
            {
                return false;
            }

            if (!TryReadAttribute(record.Slice(position, (int)length), type, recordNumber, builder))
            {
                return false;
            }

            position += (int)length;
        }
    }

    private static bool TryReadAttribute(ReadOnlySpan<byte> attribute, uint type, ulong recordNumber, RecordBuilder builder)
    {
        var nonResident = attribute[0x08] != 0;
        var nameLength = attribute[0x09];
        var flags = BinaryPrimitives.ReadUInt16LittleEndian(attribute[0x0C..]);

        if (type == AttributeList)
        {
            builder.HasAttributeList = true;
            return TryReadAttributeList(attribute, nonResident, recordNumber, builder);
        }

        if (type == Data)
        {
            return nameLength != 0 || TryReadData(attribute, nonResident, flags, recordNumber, builder);
        }

        if (type is not (StandardInformation or FileName or ReparsePoint) || nonResident)
        {
            // Other attributes are not needed. A non-resident $REPARSE_POINT is too large to read here; its tag is
            // lost (version 1 limitation). $STANDARD_INFORMATION and $FILE_NAME are always resident.
            return true;
        }

        if (!TryGetResidentValue(attribute, out var value))
        {
            return false;
        }

        return type switch
        {
            StandardInformation => TryReadStandardInformation(value, builder),
            FileName => TryReadFileName(value, builder),
            _ => TryReadReparsePoint(value, builder),
        };
    }

    /// <summary>
    /// Reads which other records hold attributes of this file. A non-resident list is too large to read here; it is only
    /// noted (<see cref="ParsedRecord.AttributeListIsNonResident"/>).
    /// </summary>
    private static bool TryReadAttributeList(ReadOnlySpan<byte> attribute, bool nonResident, ulong recordNumber, RecordBuilder builder)
    {
        if (nonResident)
        {
            builder.AttributeListIsNonResident = true;
            return true;
        }

        if (!TryGetResidentValue(attribute, out var list))
        {
            return false;
        }

        // Entries: type u32, length u16, name length u8, name offset u8, starting VCN u64, segment reference u64, id u16.
        var position = 0;
        while (position + 0x20 <= list.Length)
        {
            int length = BinaryPrimitives.ReadUInt16LittleEndian(list[(position + 4)..]);
            if (length < 0x20 || position + length > list.Length)
            {
                break;
            }

            var reference = BinaryPrimitives.ReadUInt64LittleEndian(list[(position + 0x10)..]);
            if ((reference & RecordNumberMask) != recordNumber && !builder.ExtensionRecordReferences.Contains(reference))
            {
                builder.ExtensionRecordReferences.Add(reference);
            }

            position += length;
        }

        return true;
    }

    private static bool TryGetResidentValue(ReadOnlySpan<byte> attribute, out ReadOnlySpan<byte> value)
    {
        value = default;
        if (attribute.Length < ResidentHeaderLength)
        {
            return false;
        }

        var valueLength = BinaryPrimitives.ReadUInt32LittleEndian(attribute[0x10..]);
        int valueOffset = BinaryPrimitives.ReadUInt16LittleEndian(attribute[0x14..]);
        if (valueOffset > attribute.Length || valueLength > (uint)(attribute.Length - valueOffset))
        {
            return false;
        }

        value = attribute.Slice(valueOffset, (int)valueLength);
        return true;
    }

    private static bool TryReadStandardInformation(ReadOnlySpan<byte> value, RecordBuilder builder)
    {
        if (value.Length < 0x24)
        {
            return false;
        }

        var lastModified = BinaryPrimitives.ReadInt64LittleEndian(value[0x08..]);
        builder.LastModifiedUtc = lastModified >= 0 && lastModified <= DateTime.MaxValue.ToFileTimeUtc()
            ? DateTime.FromFileTimeUtc(lastModified)
            : null;
        builder.Attributes = (FileAttributes)BinaryPrimitives.ReadUInt32LittleEndian(value[0x20..]);
        return true;
    }

    private static bool TryReadFileName(ReadOnlySpan<byte> value, RecordBuilder builder)
    {
        if (value.Length < 0x42)
        {
            return false;
        }

        var nameLength = value[0x40];
        if (0x42 + (2 * nameLength) > value.Length)
        {
            return false;
        }

        if (value[0x41] != DosNamespace)
        {
            var name = new string(MemoryMarshal.Cast<byte, char>(value.Slice(0x42, 2 * nameLength)));
            builder.Names.Add((BinaryPrimitives.ReadUInt64LittleEndian(value), name));
        }

        return true;
    }

    private static bool TryReadReparsePoint(ReadOnlySpan<byte> value, RecordBuilder builder)
    {
        if (value.Length < 4)
        {
            return false;
        }

        builder.ReparseTag = BinaryPrimitives.ReadUInt32LittleEndian(value);
        return true;
    }

    private static bool TryReadData(ReadOnlySpan<byte> attribute, bool nonResident, ushort flags, ulong recordNumber, RecordBuilder builder)
    {
        if (!nonResident)
        {
            if (!TryGetResidentValue(attribute, out var value))
            {
                return false;
            }

            builder.SetData(logicalSize: value.Length, sizeOnDisk: 0, flags, resident: true);
            return true;
        }

        var compressedOrSparse = (flags & (CompressedFlag | SparseFlag)) != 0;
        var headerLength = compressedOrSparse ? CompressedHeaderLength : NonResidentHeaderLength;
        if (attribute.Length < headerLength)
        {
            return false;
        }

        var startVcn = BinaryPrimitives.ReadUInt64LittleEndian(attribute[0x10..]);
        if (builder.DescribesMft)
        {
            int runsOffset = BinaryPrimitives.ReadUInt16LittleEndian(attribute[0x20..]);
            if (runsOffset < headerLength || runsOffset > attribute.Length || startVcn > long.MaxValue)
            {
                return false;
            }

            var runs = attribute[runsOffset..].ToArray();
            builder.MftDataPieces.Add(new MftDataPiece((long)startVcn, runs));
            if (startVcn == 0 && recordNumber == 0)
            {
                builder.DataRuns = runs;
            }
        }

        if (startVcn != 0)
        {
            return true;  // a later piece of a $DATA split across extension records; the StartVcn 0 piece has the sizes
        }

        var allocatedSize = BinaryPrimitives.ReadUInt64LittleEndian(attribute[0x28..]);
        var dataSize = BinaryPrimitives.ReadUInt64LittleEndian(attribute[0x30..]);
        var sizeOnDisk = compressedOrSparse ? BinaryPrimitives.ReadUInt64LittleEndian(attribute[0x40..]) : allocatedSize;
        if (dataSize > long.MaxValue || sizeOnDisk > long.MaxValue)
        {
            return false;
        }

        builder.SetData(logicalSize: (long)dataSize, sizeOnDisk: (long)sizeOnDisk, flags, resident: false);
        return true;
    }

    private sealed class RecordBuilder(ulong recordNumber)
    {
        public FileAttributes Attributes;
        public DateTime? LastModifiedUtc;
        public readonly List<(ulong ParentReference, string Name)> Names = [];
        public bool HasAttributeList;
        public bool AttributeListIsNonResident;
        public readonly List<ulong> ExtensionRecordReferences = [];
        public uint ReparseTag;
        public byte[]? DataRuns;
        public bool DescribesMft;
        public readonly List<MftDataPiece> MftDataPieces = [];
        private long _logicalSize;
        private long _sizeOnDisk;
        private bool _hasData;
        private bool _residentData;
        private ushort _dataFlags;

        public void SetData(long logicalSize, long sizeOnDisk, ushort flags, bool resident)
        {
            _hasData = true;
            _residentData = resident;
            _logicalSize = logicalSize;
            _sizeOnDisk = sizeOnDisk;
            _dataFlags = flags;
        }

        public ParsedRecord Build(ushort sequenceNumber, bool inUse, bool isDirectory, ulong baseRecordReference) => new()
        {
            RecordNumber = recordNumber,
            SequenceNumber = sequenceNumber,
            InUse = inUse,
            IsDirectory = isDirectory,
            BaseRecordReference = baseRecordReference,
            Attributes = Attributes,
            LastModifiedUtc = LastModifiedUtc,
            Names = Names,
            LogicalSize = _logicalSize,
            SizeOnDisk = _sizeOnDisk,
            HasData = _hasData,
            IsResidentData = _residentData,
            IsCompressed = (_dataFlags & CompressedFlag) != 0,
            IsSparse = (_dataFlags & SparseFlag) != 0,
            ReparseTag = ReparseTag,
            HasAttributeList = HasAttributeList,
            AttributeListIsNonResident = AttributeListIsNonResident,
            ExtensionRecordReferences = ExtensionRecordReferences.Count == 0 ? [] : ExtensionRecordReferences,
            DataRuns = DataRuns,
            MftDataPieces = MftDataPieces.Count == 0 ? [] : MftDataPieces,
        };
    }
}
