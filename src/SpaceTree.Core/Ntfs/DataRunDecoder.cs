namespace SpaceTree.Core.Ntfs;

/// <summary>One extent of a non-resident attribute.</summary>
/// <param name="Lcn">First logical cluster on the Volume; null for a sparse run (no clusters allocated).</param>
/// <param name="ClusterCount">Number of clusters in the run.</param>
public readonly record struct DataRun(long? Lcn, long ClusterCount);

/// <summary>Decodes an NTFS data-run (mapping pairs) list into extents.</summary>
public static class DataRunDecoder
{
    /// <summary>
    /// Decodes runs until a 0 header byte (or the end of the input). Each header byte's low nibble is the
    /// size of the unsigned length field, its high nibble the size of the signed offset field, which is
    /// relative to the previous run's LCN. An offset field of size 0 marks a sparse run.
    /// </summary>
    /// <exception cref="InvalidDataException">A run's fields run past the end of the input or are oversized.</exception>
    public static IReadOnlyList<DataRun> Decode(ReadOnlySpan<byte> runs)
    {
        var result = new List<DataRun>();
        long lcn = 0;
        var position = 0;
        while (position < runs.Length && runs[position] != 0)
        {
            var header = runs[position++];
            var lengthSize = header & 0x0F;
            var offsetSize = header >> 4;
            if (lengthSize is 0 or > 8 || offsetSize > 8 || position + lengthSize + offsetSize > runs.Length)
            {
                throw new InvalidDataException($"Malformed data run at byte {position - 1}.");
            }

            var clusterCount = (long)ReadUnsigned(runs.Slice(position, lengthSize));
            position += lengthSize;

            if (offsetSize == 0)
            {
                result.Add(new DataRun(null, clusterCount));
                continue;
            }

            lcn += ReadSigned(runs.Slice(position, offsetSize));
            position += offsetSize;
            result.Add(new DataRun(lcn, clusterCount));
        }

        return result;
    }

    private static ulong ReadUnsigned(ReadOnlySpan<byte> field)
    {
        ulong value = 0;
        for (var i = field.Length - 1; i >= 0; i--)
        {
            value = (value << 8) | field[i];
        }

        return value;
    }

    private static long ReadSigned(ReadOnlySpan<byte> field)
    {
        var value = ReadUnsigned(field);
        var unusedBits = 64 - (8 * field.Length);
        return unusedBits == 0 ? (long)value : ((long)(value << unusedBits)) >> unusedBits;
    }
}
