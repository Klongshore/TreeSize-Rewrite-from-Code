namespace SpaceTree.Core.ViewModels;

/// <summary>One Volume in the Volume picker.</summary>
public sealed class VolumeViewModel
{
    public VolumeViewModel(VolumeInfo volume)
    {
        ArgumentNullException.ThrowIfNull(volume);
        Volume = volume;
    }

    public VolumeInfo Volume { get; }

    public string RootPath => Volume.RootPath;

    public string Label => Volume.Label;

    public string KindText => Volume.Kind switch
    {
        VolumeKind.CdRom => "CD/DVD",
        VolumeKind.Ram => "RAM disk",
        var kind => kind.ToString(),
    };

    public string FileSystem => Volume.FileSystem;

    public long UsedBytes => Math.Max(0, Volume.TotalBytes - Volume.FreeBytes);

    public string UsedText => SizeFormatter.Format(UsedBytes);

    public string FreeText => SizeFormatter.Format(Volume.FreeBytes);

    /// <summary>Used ÷ total, from 0 to 1, for the used-space bar; 0 when the total is unknown.</summary>
    public double UsedFraction => Volume.TotalBytes > 0 ? (double)UsedBytes / Volume.TotalBytes : 0;
}
