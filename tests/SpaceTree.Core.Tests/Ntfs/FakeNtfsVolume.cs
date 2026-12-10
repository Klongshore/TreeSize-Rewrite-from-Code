using System.Buffers.Binary;
using SpaceTree.Core.Ntfs;

namespace SpaceTree.Core.Tests.Ntfs;

/// <summary>An in-memory NTFS Volume image. Fails any read that isn't sector-aligned, like a raw Volume handle.</summary>
internal sealed class FakeNtfsVolume(NtfsVolumeData data, byte[] image) : INtfsVolume
{
    public NtfsVolumeData Data { get; } = data;

    public int ReadCount { get; private set; }

    public Action? OnRead { get; set; }

    public void Read(long offset, Span<byte> destination)
    {
        if (offset % Data.BytesPerSector != 0 || destination.Length % Data.BytesPerSector != 0)
        {
            throw new IOException($"Unaligned read of {destination.Length} bytes at {offset}.");
        }

        ReadCount++;
        OnRead?.Invoke();
        image.AsSpan((int)offset, destination.Length).CopyTo(destination);
    }
}

/// <summary>
/// Lays out MFT records on a fake Volume. Records 0 (<c>$MFT</c>), 5 (the root folder) and 11 (<c>$Extend</c>) are
/// added for you. Every record has sequence number 1, so a record's file reference is <see cref="Ref"/>.
/// </summary>
internal sealed class FakeNtfsVolumeBuilder
{
    public const ulong Root = 5;
    public const ulong Extend = 11;

    private readonly Dictionary<ulong, MftRecordBuilder> _records = [];
    private int _bytesPerSector = 512;
    private int _bytesPerCluster = 4096;
    private int _recordSize = 1024;
    private long _recordCount = 64;
    private long? _validRecordCount;
    private List<long> _extentLcns = [16];
    private ulong? _mftExtensionRecord;

    public FakeNtfsVolumeBuilder()
    {
        _records[Root] = new MftRecordBuilder().AsDirectory().WithSequenceNumber(5)
            .AddStandardInformation(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), FileAttributes.Directory)
            .AddFileName(Ref(Root), ".");
        _records[Extend] = new MftRecordBuilder().AsDirectory()
            .AddStandardInformation(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), FileAttributes.Directory)
            .AddFileName(Ref(Root), "$Extend");
    }

    /// <summary>The file reference of a record added by this builder (the root folder has sequence number 5).</summary>
    public static ulong Ref(ulong recordNumber) => ((recordNumber == Root ? 5UL : 1UL) << 48) | recordNumber;

    public static DateTime Modified { get; } = new(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    public FakeNtfsVolumeBuilder WithGeometry(int bytesPerSector, int bytesPerCluster, int recordSize)
    {
        _bytesPerSector = bytesPerSector;
        _bytesPerCluster = bytesPerCluster;
        _recordSize = recordSize;
        return this;
    }

    public FakeNtfsVolumeBuilder WithRecordCount(long recordCount, long? validRecordCount = null)
    {
        _recordCount = recordCount;
        _validRecordCount = validRecordCount;
        return this;
    }

    /// <summary>Splits the MFT into equal extents starting at these clusters (in MFT order).</summary>
    public FakeNtfsVolumeBuilder WithMftExtentsAt(params long[] lcns)
    {
        _extentLcns = [.. lcns];
        return this;
    }

    /// <summary>
    /// Record 0 keeps only the first extent's runs and gets an <c>$ATTRIBUTE_LIST</c>; the runs of the other extents
    /// move to this extension record of record 0, as on a heavily fragmented MFT.
    /// </summary>
    public FakeNtfsVolumeBuilder WithMftRunsInExtensionRecord(ulong recordNumber)
    {
        _mftExtensionRecord = recordNumber;
        return this;
    }

    public FakeNtfsVolumeBuilder Record(ulong recordNumber, MftRecordBuilder record)
    {
        _records[recordNumber] = record;
        return this;
    }

    public FakeNtfsVolumeBuilder Folder(ulong recordNumber, ulong parent, string name) =>
        Record(recordNumber, new MftRecordBuilder().AsDirectory()
            .AddStandardInformation(Modified, FileAttributes.Directory)
            .AddFileName(Ref(parent), name));

    public FakeNtfsVolumeBuilder File(ulong recordNumber, ulong parent, string name, ulong size = 10_000) =>
        Record(recordNumber, new MftRecordBuilder()
            .AddStandardInformation(Modified, FileAttributes.Archive)
            .AddFileName(Ref(parent), name)
            .AddNonResidentData(allocatedSize: RoundUp(size, 4096), dataSize: size));

    public FakeNtfsVolume Build()
    {
        var mftBytes = _recordCount * _recordSize;
        var mftClusters = mftBytes / _bytesPerCluster;
        var clustersPerExtent = mftClusters / _extentLcns.Count;
        if (mftBytes % _bytesPerCluster != 0 || mftClusters % _extentLcns.Count != 0)
        {
            throw new InvalidOperationException("The MFT must split into whole clusters per extent.");
        }

        var extents = _extentLcns.Select(lcn => (Lcn: lcn, Clusters: clustersPerExtent)).ToList();
        var recordZero = new MftRecordBuilder()
            .WithSize(_recordSize, 512)
            .AddStandardInformation(Modified, FileAttributes.Hidden | FileAttributes.System)
            .AddFileName(Ref(Root), "$MFT");
        if (_mftExtensionRecord is { } extension)
        {
            recordZero.AddAttributeList()
                .AddNonResidentData((ulong)mftBytes, (ulong)mftBytes, dataRuns: EncodeRuns(extents.Take(1)));
            _records[extension] = new MftRecordBuilder()
                .WithBaseRecord(Ref(0))
                .AddNonResidentData(0, 0, startVcn: (ulong)clustersPerExtent, dataRuns: EncodeRuns(extents.Skip(1)));
        }
        else
        {
            recordZero.AddNonResidentData((ulong)mftBytes, (ulong)mftBytes, dataRuns: EncodeRuns(extents));
        }

        _records[0] = recordZero;

        var lastCluster = extents.Max(e => e.Lcn + e.Clusters);
        var image = new byte[(lastCluster + 1) * _bytesPerCluster];
        foreach (var (recordNumber, builder) in _records)
        {
            var bytes = builder.WithSize(_recordSize, 512).Build();
            var logical = (long)recordNumber * _recordSize;
            var extent = extents[(int)(logical / _bytesPerCluster / clustersPerExtent)];
            var offset = (extent.Lcn * _bytesPerCluster) + (logical % (clustersPerExtent * _bytesPerCluster));
            bytes.CopyTo(image, offset);
        }

        var data = new NtfsVolumeData(
            _bytesPerSector,
            _bytesPerCluster,
            _recordSize,
            MftStartLcn: _extentLcns[0],
            MftValidDataLength: (_validRecordCount ?? _recordCount) * _recordSize,
            VolumeSerialNumber: 0x1234_5678_9ABC_DEF0);
        return new FakeNtfsVolume(data, image);
    }

    /// <summary>Encodes runs with 4-byte length and 4-byte (relative, signed) offset fields.</summary>
    private static byte[] EncodeRuns(IEnumerable<(long Lcn, long Clusters)> runs)
    {
        var bytes = new List<byte>();
        long previous = 0;
        foreach (var (lcn, clusters) in runs)
        {
            bytes.Add(0x44);
            var field = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(field, (uint)clusters);
            bytes.AddRange(field);
            BinaryPrimitives.WriteInt32LittleEndian(field, (int)(lcn - previous));
            bytes.AddRange(field);
            previous = lcn;
        }

        bytes.Add(0);
        return [.. bytes];
    }

    private static ulong RoundUp(ulong size, ulong unit) => (size + unit - 1) / unit * unit;
}
