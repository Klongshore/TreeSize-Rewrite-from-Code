namespace SpaceTree.Core.Ntfs;

/// <summary>What <c>FSCTL_GET_NTFS_VOLUME_DATA</c> reports about an NTFS Volume, as far as a Fast Scan needs it.</summary>
public sealed record NtfsVolumeData(
    int BytesPerSector,
    int BytesPerCluster,
    int BytesPerFileRecordSegment,
    long MftStartLcn,
    long MftValidDataLength,
    ulong VolumeSerialNumber);

/// <summary>Raw read access to an NTFS Volume. Implemented over <c>\\.\X:</c> in SpaceTree.Scanners.</summary>
public interface INtfsVolume
{
    NtfsVolumeData Data { get; }

    /// <summary>
    /// Fills <paramref name="destination"/> from the Volume. <paramref name="offset"/> and the length are multiples of
    /// <see cref="NtfsVolumeData.BytesPerSector"/>, and <paramref name="destination"/> starts at an address aligned to it.
    /// </summary>
    void Read(long offset, Span<byte> destination);
}
