namespace SpaceTree.Core.Ntfs;

/// <summary>Where each part of the MFT lies on the Volume, from the <c>$MFT</c>'s data-run pieces.</summary>
internal sealed class MftMap
{
    private readonly List<(long Vcn, long? Lcn, long Clusters)> _extents;
    private readonly long _bytesPerCluster;

    private MftMap(List<(long Vcn, long? Lcn, long Clusters)> extents, long bytesPerCluster)
    {
        _extents = extents;
        _bytesPerCluster = bytesPerCluster;
        MappedClusters = extents.Where(e => e.Lcn is not null).Sum(e => e.Clusters);
    }

    /// <summary>Clusters of the MFT whose place on the Volume is known.</summary>
    public long MappedClusters { get; }

    /// <summary>Decodes every piece (the same piece listed twice counts once) into extents ordered by VCN.</summary>
    /// <exception cref="InvalidDataException">A piece's runs are malformed.</exception>
    public static MftMap From(IEnumerable<MftDataPiece> pieces, long bytesPerCluster)
    {
        var extents = new List<(long Vcn, long? Lcn, long Clusters)>();
        foreach (var piece in pieces.DistinctBy(p => p.StartVcn))
        {
            var vcn = piece.StartVcn;
            foreach (var run in DataRunDecoder.Decode(piece.Runs))
            {
                extents.Add((vcn, run.Lcn, run.ClusterCount));
                vcn += run.ClusterCount;
            }
        }

        extents.Sort((x, y) => x.Vcn.CompareTo(y.Vcn));
        return new MftMap(extents, bytesPerCluster);
    }

    /// <summary>The mapped parts of MFT bytes [start, end): their MFT byte range and Volume byte offset.</summary>
    public IEnumerable<(long From, long To, long VolumeOffset)> Locate(long start, long end)
    {
        foreach (var (vcn, lcn, clusters) in _extents)
        {
            var extentStart = vcn * _bytesPerCluster;
            var extentEnd = extentStart + (clusters * _bytesPerCluster);
            var from = Math.Max(start, extentStart);
            var to = Math.Min(end, extentEnd);
            if (lcn is { } firstCluster && from < to)
            {
                yield return (from, to, (firstCluster * _bytesPerCluster) + (from - extentStart));
            }
        }
    }

    /// <summary>True when every byte of MFT bytes [start, end) is mapped.</summary>
    public bool Covers(long start, long end) => Locate(start, end).Sum(part => part.To - part.From) >= end - start;
}
