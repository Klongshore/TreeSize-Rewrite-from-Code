using System.Runtime.InteropServices;

namespace SpaceTree.Core.Ntfs;

/// <summary>
/// Reads and parses every MFT record of a Volume: finds the MFT's extents from record 0 (and, on a heavily fragmented
/// MFT, from record 0's extension records), reads them in large sector-aligned chunks and parses each chunk in
/// parallel while the next one is read.
/// </summary>
internal static class MftReader
{
    private const int TargetChunkBytes = 8 * 1024 * 1024;

    /// <returns>The parsed records by record number (null where a record is unreadable), or null when cancelled.</returns>
    /// <exception cref="InvalidDataException">Record 0 can't be parsed, or the Volume data is implausible.</exception>
    public static ParsedRecord?[]? ReadAll(INtfsVolume volume, CancellationToken ct)
    {
        var data = volume.Data;
        Validate(data);
        var recordSize = data.BytesPerFileRecordSegment;
        var validLength = data.MftValidDataLength / recordSize * recordSize;
        var records = new ParsedRecord?[validLength / recordSize];

        var recordZero = ReadRecordZero(volume);
        var map = MftMap.From(recordZero.MftDataPieces, data.BytesPerCluster);

        // Chunk boundaries fall on record, cluster and sector boundaries (all powers of two).
        var chunkBytes = Math.Max(TargetChunkBytes, Math.Max(data.BytesPerCluster, Math.Max(recordSize, data.BytesPerSector)));
        var chunkCount = (int)((validLength + chunkBytes - 1) / chunkBytes);
        var complete = new bool[chunkCount];
        AlignedBuffer[] buffers = [new(chunkBytes, data.BytesPerSector), new(chunkBytes, data.BytesPerSector)];

        while (true)
        {
            var mappedBefore = map.MappedClusters;
            var pending = Enumerable.Range(0, chunkCount).Where(chunk => !complete[chunk]).ToList();
            Task parsing = Task.CompletedTask;
            for (var i = 0; i < pending.Count; i++)
            {
                if (ct.IsCancellationRequested)
                {
                    parsing.GetAwaiter().GetResult();
                    return null;
                }

                var chunk = pending[i];
                var start = (long)chunk * chunkBytes;
                var end = Math.Min(start + chunkBytes, validLength);
                var buffer = buffers[i % 2];
                ReadChunk(volume, map, start, end, buffer.Span);
                complete[chunk] = map.Covers(start, end);

                // The other buffer is free once the previous chunk is parsed.
                parsing.GetAwaiter().GetResult();
                parsing = Task.Run(() => ParseChunk(buffer, start, end, recordSize, records), CancellationToken.None);
            }

            parsing.GetAwaiter().GetResult();
            if (ct.IsCancellationRequested)
            {
                return null;
            }

            if (Array.TrueForAll(complete, c => c))
            {
                return records;
            }

            // Part of the MFT is mapped only by runs held in extension records of record 0, which are now read.
            // A corrupt extension record only leaves its part unread.
            map = MftMap.From(CollectMftPieces(records, recordZero), data.BytesPerCluster, skipMalformed: true);
            if (map.MappedClusters == mappedBefore)
            {
                return records;  // nothing more can be located; the unmapped records stay unreadable
            }
        }
    }

    private static void Validate(NtfsVolumeData data)
    {
        static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;

        if (!IsPowerOfTwo(data.BytesPerSector) || !IsPowerOfTwo(data.BytesPerCluster) || !IsPowerOfTwo(data.BytesPerFileRecordSegment)
            || data.BytesPerFileRecordSegment % MftRecordParser.UpdateSequenceStride != 0
            || data.MftStartLcn < 0 || data.MftValidDataLength < 0
            || data.MftValidDataLength / data.BytesPerFileRecordSegment > Array.MaxLength)
        {
            throw new InvalidDataException("The Volume reports an unusable MFT geometry.");
        }
    }

    private static ParsedRecord ReadRecordZero(INtfsVolume volume)
    {
        var data = volume.Data;
        var length = RoundUp(data.BytesPerFileRecordSegment, data.BytesPerSector);
        var buffer = new AlignedBuffer(length, data.BytesPerSector);
        volume.Read(data.MftStartLcn * data.BytesPerCluster, buffer.Span);
        if (!MftRecordParser.TryParse(
                buffer.Span[..data.BytesPerFileRecordSegment], MftRecordParser.UpdateSequenceStride, 0, out var recordZero)
            || recordZero.MftDataPieces.Count == 0)
        {
            throw new InvalidDataException("MFT record 0 ($MFT) can't be read.");
        }

        return recordZero;
    }

    /// <summary>Reads the mapped parts of MFT bytes [start, end) into <paramref name="buffer"/>; unmapped parts are zero.</summary>
    private static void ReadChunk(INtfsVolume volume, MftMap map, long start, long end, Span<byte> buffer)
    {
        var sector = volume.Data.BytesPerSector;
        buffer[..(int)(end - start)].Clear();
        foreach (var (from, to, volumeOffset) in map.Locate(start, end))
        {
            var length = RoundUp((int)(to - from), sector);
            volume.Read(volumeOffset, buffer.Slice((int)(from - start), length));
        }
    }

    private static void ParseChunk(AlignedBuffer buffer, long start, long end, int recordSize, ParsedRecord?[] records)
    {
        var firstRecord = start / recordSize;
        var count = (int)((end - start) / recordSize);
        Parallel.For(0, count, i =>
        {
            var record = buffer.Span.Slice(i * recordSize, recordSize);
            var recordNumber = firstRecord + i;
            records[recordNumber] = MftRecordParser.TryParse(record, MftRecordParser.UpdateSequenceStride, (ulong)recordNumber, out var parsed)
                ? parsed
                : null;
        });
    }

    /// <summary>The <c>$MFT</c> data pieces of record 0 and of its in-use extension records.</summary>
    private static IEnumerable<MftDataPiece> CollectMftPieces(ParsedRecord?[] records, ParsedRecord recordZero)
    {
        var recordZeroReference = (ulong)recordZero.SequenceNumber << 48;
        foreach (var piece in recordZero.MftDataPieces)
        {
            yield return piece;
        }

        foreach (var record in records)
        {
            if (record is { InUse: true, MftDataPieces.Count: > 0 } && record.BaseRecordReference == recordZeroReference)
            {
                foreach (var piece in record.MftDataPieces)
                {
                    yield return piece;
                }
            }
        }
    }

    private static int RoundUp(int value, int unit) => (value + unit - 1) / unit * unit;

    /// <summary>A pinned buffer whose first byte sits at an address aligned to the sector size.</summary>
    private sealed class AlignedBuffer
    {
        private readonly byte[] _array;
        private readonly int _offset;
        private readonly int _length;

        public AlignedBuffer(int length, int alignment)
        {
            _array = GC.AllocateUninitializedArray<byte>(length + alignment, pinned: true);
            var address = (long)Marshal.UnsafeAddrOfPinnedArrayElement(_array, 0);
            _offset = (int)((alignment - (address % alignment)) % alignment);
            _length = length;
        }

        public Span<byte> Span => _array.AsSpan(_offset, _length);
    }
}
