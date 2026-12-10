using System.Buffers.Binary;
using System.Text;

namespace SpaceTree.Core.Tests.Ntfs;

/// <summary>
/// Builds valid NTFS MFT records (header, update-sequence fixups, attributes) for parser tests,
/// following the on-disk layout of NTFS 3.1.
/// </summary>
internal sealed class MftRecordBuilder
{
    private const int UpdateSequenceOffset = 0x30;

    private readonly List<byte[]> _attributes = [];
    private int _recordSize = 1024;
    private int _updateSequenceStride = 512;
    private ushort _updateSequenceNumber = 0x0007;
    private ushort _sequenceNumber = 1;
    private bool _inUse = true;
    private bool _isDirectory;
    private ulong _baseRecordReference;
    private ushort _nextAttributeId;

    public int UpdateSequenceStride => _updateSequenceStride;

    public MftRecordBuilder WithSize(int recordSize, int updateSequenceStride)
    {
        _recordSize = recordSize;
        _updateSequenceStride = updateSequenceStride;
        return this;
    }

    public MftRecordBuilder WithSequenceNumber(ushort sequenceNumber)
    {
        _sequenceNumber = sequenceNumber;
        return this;
    }

    public MftRecordBuilder NotInUse()
    {
        _inUse = false;
        return this;
    }

    public MftRecordBuilder AsDirectory()
    {
        _isDirectory = true;
        return this;
    }

    public MftRecordBuilder WithBaseRecord(ulong baseRecordReference)
    {
        _baseRecordReference = baseRecordReference;
        return this;
    }

    public MftRecordBuilder AddStandardInformation(DateTime lastModifiedUtc, FileAttributes attributes)
    {
        var value = new byte[0x48];
        var fileTime = lastModifiedUtc.ToFileTimeUtc();
        BinaryPrimitives.WriteInt64LittleEndian(value.AsSpan(0x00), fileTime);              // created
        BinaryPrimitives.WriteInt64LittleEndian(value.AsSpan(0x08), fileTime);              // last modified
        BinaryPrimitives.WriteInt64LittleEndian(value.AsSpan(0x10), fileTime - 1);          // MFT record changed
        BinaryPrimitives.WriteInt64LittleEndian(value.AsSpan(0x18), fileTime - 2);          // last access
        BinaryPrimitives.WriteUInt32LittleEndian(value.AsSpan(0x20), (uint)attributes);
        return AddResident(0x10, value);
    }

    public MftRecordBuilder AddFileName(ulong parentReference, string name, byte nameSpace = 1)
    {
        var value = new byte[0x42 + (name.Length * 2)];
        BinaryPrimitives.WriteUInt64LittleEndian(value.AsSpan(0x00), parentReference);
        // Sizes stored in $FILE_NAME are stale on real volumes; fill them with junk the parser must ignore.
        BinaryPrimitives.WriteUInt64LittleEndian(value.AsSpan(0x28), 0xDEAD);
        BinaryPrimitives.WriteUInt64LittleEndian(value.AsSpan(0x30), 0xBEEF);
        value[0x40] = (byte)name.Length;
        value[0x41] = nameSpace;
        Encoding.Unicode.GetBytes(name).CopyTo(value, 0x42);
        return AddResident(0x30, value);
    }

    public MftRecordBuilder AddResidentData(int length, string? streamName = null) =>
        AddResident(0x80, new byte[length], streamName);

    public MftRecordBuilder AddNonResidentData(
        ulong allocatedSize,
        ulong dataSize,
        ulong startVcn = 0,
        ushort flags = 0,
        ulong totalAllocated = 0,
        byte[]? dataRuns = null,
        string? streamName = null)
    {
        var compressedOrSparse = (flags & 0x8001) != 0;
        var headerLength = compressedOrSparse ? 0x48 : 0x40;
        var nameBytes = streamName is null ? [] : Encoding.Unicode.GetBytes(streamName);
        var runsOffset = Align8(headerLength + nameBytes.Length);
        var runs = dataRuns ?? [0x11, 0x01, 0x01, 0x00];
        var attribute = new byte[Align8(runsOffset + runs.Length)];

        WriteAttributeHeader(attribute, 0x80, nonResident: true, nameBytes, nameOffset: headerLength, flags);
        BinaryPrimitives.WriteUInt64LittleEndian(attribute.AsSpan(0x10), startVcn);
        BinaryPrimitives.WriteUInt64LittleEndian(attribute.AsSpan(0x18), startVcn);     // last VCN (not used)
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(0x20), (ushort)runsOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(attribute.AsSpan(0x28), allocatedSize);
        BinaryPrimitives.WriteUInt64LittleEndian(attribute.AsSpan(0x30), dataSize);
        BinaryPrimitives.WriteUInt64LittleEndian(attribute.AsSpan(0x38), dataSize);     // initialized size
        if (compressedOrSparse)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(attribute.AsSpan(0x40), totalAllocated);
        }

        runs.CopyTo(attribute, runsOffset);
        _attributes.Add(attribute);
        return this;
    }

    public MftRecordBuilder AddReparsePoint(uint tag)
    {
        var value = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(value.AsSpan(0), tag);
        BinaryPrimitives.WriteUInt16LittleEndian(value.AsSpan(4), 8);  // reparse data length
        return AddResident(0xC0, value);
    }

    public MftRecordBuilder AddAttributeList() => AddResident(0x20, new byte[0x20]);

    /// <summary>A resident <c>$ATTRIBUTE_LIST</c> with one 0x20-byte entry per segment reference.</summary>
    public MftRecordBuilder AddAttributeList(params ulong[] segmentReferences)
    {
        var value = new byte[0x20 * segmentReferences.Length];
        for (var i = 0; i < segmentReferences.Length; i++)
        {
            var entry = value.AsSpan(i * 0x20);
            BinaryPrimitives.WriteUInt32LittleEndian(entry, 0x30);                  // type (not used by the parser)
            BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], 0x20);             // entry length
            BinaryPrimitives.WriteUInt64LittleEndian(entry[0x10..], segmentReferences[i]);
        }

        return AddResident(0x20, value);
    }

    /// <summary>A non-resident <c>$ATTRIBUTE_LIST</c>: its entries live in clusters the parser doesn't read.</summary>
    public MftRecordBuilder AddNonResidentAttributeList() =>
        AddNonResident(0x20);

    private MftRecordBuilder AddNonResident(uint type)
    {
        var attribute = new byte[0x48];
        WriteAttributeHeader(attribute, type, nonResident: true, [], nameOffset: 0x40, flags: 0);
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(0x20), 0x40);
        _attributes.Add(attribute);
        return this;
    }

    /// <summary>Builds the record as <c>FSCTL_GET_NTFS_FILE_RECORD</c> may return it: the fixups already applied.</summary>
    public byte[] BuildWithFixupsApplied()
    {
        var record = Build();
        var offset = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0x04));
        var sectors = _recordSize / _updateSequenceStride;
        for (var sector = 0; sector < sectors; sector++)
        {
            record.AsSpan(offset + 2 + (2 * sector), 2).CopyTo(record.AsSpan(((sector + 1) * _updateSequenceStride) - 2));
        }

        return record;
    }

    /// <summary>Builds the record as it sits on disk: sector ends hold the update sequence number.</summary>
    public byte[] Build()
    {
        var sectors = _recordSize / _updateSequenceStride;
        var updateSequenceCount = (ushort)(sectors + 1);
        var firstAttributeOffset = Align8(UpdateSequenceOffset + (2 * updateSequenceCount));
        var record = new byte[_recordSize];

        "FILE"u8.CopyTo(record);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(0x04), UpdateSequenceOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(0x06), updateSequenceCount);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(0x10), _sequenceNumber);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(0x12), 1);               // hard link count
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(0x14), (ushort)firstAttributeOffset);
        var flags = (ushort)((_inUse ? 0x1 : 0) | (_isDirectory ? 0x2 : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(0x16), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(0x1C), (uint)_recordSize);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(0x20), _baseRecordReference);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(0x28), _nextAttributeId);

        var position = firstAttributeOffset;
        foreach (var attribute in _attributes)
        {
            attribute.CopyTo(record, position);
            position += attribute.Length;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(position), 0xFFFFFFFF);
        position += 8;
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(0x18), (uint)position);  // bytes in use
        if (position > _recordSize - 2)
        {
            throw new InvalidOperationException("Attributes do not fit in the record.");
        }

        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(UpdateSequenceOffset), _updateSequenceNumber);
        for (var sector = 0; sector < sectors; sector++)
        {
            var sectorEnd = ((sector + 1) * _updateSequenceStride) - 2;
            var savedValueOffset = UpdateSequenceOffset + 2 + (2 * sector);
            record.AsSpan(sectorEnd, 2).CopyTo(record.AsSpan(savedValueOffset));
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(sectorEnd), _updateSequenceNumber);
        }

        return record;
    }

    private MftRecordBuilder AddResident(uint type, byte[] value, string? streamName = null)
    {
        var nameBytes = streamName is null ? [] : Encoding.Unicode.GetBytes(streamName);
        var valueOffset = Align8(0x18 + nameBytes.Length);
        var attribute = new byte[Align8(valueOffset + value.Length)];

        WriteAttributeHeader(attribute, type, nonResident: false, nameBytes, nameOffset: 0x18, flags: 0);
        BinaryPrimitives.WriteUInt32LittleEndian(attribute.AsSpan(0x10), (uint)value.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(0x14), (ushort)valueOffset);
        value.CopyTo(attribute, valueOffset);
        _attributes.Add(attribute);
        return this;
    }

    private void WriteAttributeHeader(byte[] attribute, uint type, bool nonResident, byte[] nameBytes, int nameOffset, ushort flags)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(attribute.AsSpan(0x00), type);
        BinaryPrimitives.WriteUInt32LittleEndian(attribute.AsSpan(0x04), (uint)attribute.Length);
        attribute[0x08] = nonResident ? (byte)1 : (byte)0;
        attribute[0x09] = (byte)(nameBytes.Length / 2);
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(0x0A), (ushort)nameOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(0x0C), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(0x0E), _nextAttributeId++);
        nameBytes.CopyTo(attribute, nameOffset);
    }

    private static int Align8(int value) => (value + 7) & ~7;
}
