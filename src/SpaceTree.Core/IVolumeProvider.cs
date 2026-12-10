namespace SpaceTree.Core;

/// <summary>Lists the Volumes on this computer. Implemented in SpaceTree.Scanners; faked in Core tests.</summary>
public interface IVolumeProvider
{
    /// <summary>Every ready Volume; drives that aren't ready (an empty card reader) are left out.</summary>
    IReadOnlyList<VolumeInfo> GetVolumes();

    /// <summary>The Volume that holds <paramref name="path"/>, including Volumes mounted in a folder.</summary>
    VolumeInfo GetVolumeFor(string path);
}
