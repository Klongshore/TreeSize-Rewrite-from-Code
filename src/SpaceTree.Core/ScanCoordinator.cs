namespace SpaceTree.Core;

/// <summary>
/// Decides which scanner a Volume gets: a Fast Scan when running as administrator on a Volume that supports one,
/// a Walk Scan everywhere else. Also decides when to offer "Restart as administrator for fast scan".
/// Choosing never touches the Volume.
/// </summary>
public sealed class ScanCoordinator(bool isAdministrator, IScanner walkScanner, IScanner fastScanner)
{
    private readonly IScanner _walkScanner = walkScanner ?? throw new ArgumentNullException(nameof(walkScanner));
    private readonly IScanner _fastScanner = fastScanner ?? throw new ArgumentNullException(nameof(fastScanner));

    public bool IsAdministrator { get; } = isAdministrator;

    /// <summary>The Fast Scan when running as administrator on a Volume that supports it, otherwise the Walk Scan.</summary>
    public IScanner ChooseScanner(VolumeInfo volume) =>
        IsAdministrator && SupportsFastScan(volume) ? _fastScanner : _walkScanner;

    /// <summary>
    /// True when not running as administrator on a Volume where restarting as administrator would give a Fast Scan.
    /// </summary>
    public bool ShowElevationBanner(VolumeInfo volume) => !IsAdministrator && SupportsFastScan(volume);

    /// <summary>
    /// A local (Fixed or Removable) NTFS Volume with a drive letter: the raw Volume a Fast Scan reads is opened by drive
    /// letter, and a mapped network share reports the server's file system but can't be read raw.
    /// </summary>
    public static bool SupportsFastScan(VolumeInfo volume)
    {
        ArgumentNullException.ThrowIfNull(volume);
        return volume.Kind is VolumeKind.Fixed or VolumeKind.Removable
            && string.Equals(volume.FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase)
            && IsDriveLetterRoot(volume.RootPath);
    }

    /// <summary>True for <c>C:</c> or <c>C:\</c>; false for folder mount points, UNC paths and Volume GUID paths.</summary>
    public static bool IsDriveLetterRoot(string rootPath)
    {
        ArgumentNullException.ThrowIfNull(rootPath);
        return rootPath.Length is 2 or 3
            && char.IsAsciiLetter(rootPath[0])
            && rootPath[1] == ':'
            && (rootPath.Length == 2 || rootPath[2] == '\\');
    }
}
