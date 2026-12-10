using Moq;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class ScanCoordinatorTests
{
    private readonly IScanner _walk = new Mock<IScanner>().Object;
    private readonly IScanner _fast = new Mock<IScanner>().Object;

    [TestMethod]
    [DataRow(true, "NTFS", true)]
    [DataRow(true, "FAT32", false)]
    [DataRow(false, "NTFS", false)]
    [DataRow(false, "FAT32", false)]
    [DataRow(true, "ReFS", false)]
    [DataRow(true, "exFAT", false)]
    [DataRow(true, "ntfs", true)]
    public void given_admin_rights_and_file_system_when_choosing_then_fast_scan_only_for_admin_on_ntfs(bool isAdministrator, string fileSystem, bool expectFast)
    {
        var coordinator = new ScanCoordinator(isAdministrator, _walk, _fast);

        var chosen = coordinator.ChooseScanner(Volume(@"C:\", fileSystem));

        Assert.AreSame(expectFast ? _fast : _walk, chosen);
    }

    [TestMethod]
    [DataRow(VolumeKind.Network)]
    [DataRow(VolumeKind.CdRom)]
    [DataRow(VolumeKind.Ram)]
    [DataRow(VolumeKind.Unknown)]
    public void given_administrator_on_an_ntfs_volume_that_is_not_local_when_choosing_then_walk_scan_is_used(VolumeKind kind)
    {
        var coordinator = new ScanCoordinator(isAdministrator: true, _walk, _fast);

        Assert.AreSame(_walk, coordinator.ChooseScanner(Volume(@"Z:\", "NTFS") with { Kind = kind }));
    }

    [TestMethod]
    [DataRow(VolumeKind.Fixed)]
    [DataRow(VolumeKind.Removable)]
    public void given_administrator_on_a_local_ntfs_volume_when_choosing_then_fast_scan_is_used(VolumeKind kind)
    {
        var coordinator = new ScanCoordinator(isAdministrator: true, _walk, _fast);

        Assert.AreSame(_fast, coordinator.ChooseScanner(Volume(@"E:\", "NTFS") with { Kind = kind }));
    }

    [TestMethod]
    [DataRow(@"C:\Mounts\Data\")]
    [DataRow(@"\\server\share\")]
    [DataRow(@"\\?\Volume{0}\")]
    public void given_administrator_on_ntfs_without_a_drive_letter_when_choosing_then_walk_scan_is_used(string rootPath)
    {
        var coordinator = new ScanCoordinator(isAdministrator: true, _walk, _fast);

        Assert.AreSame(_walk, coordinator.ChooseScanner(Volume(rootPath, "NTFS")));
    }

    [TestMethod]
    [DataRow(false, "NTFS", true)]
    [DataRow(true, "NTFS", false)]
    [DataRow(false, "FAT32", false)]
    [DataRow(true, "FAT32", false)]
    [DataRow(false, "ReFS", false)]
    public void given_admin_rights_and_file_system_when_asked_for_the_elevation_banner_then_it_shows_only_without_admin_on_ntfs(bool isAdministrator, string fileSystem, bool expectBanner)
    {
        var coordinator = new ScanCoordinator(isAdministrator, _walk, _fast);

        Assert.AreEqual(expectBanner, coordinator.ShowElevationBanner(Volume(@"C:\", fileSystem)));
    }

    [TestMethod]
    public void given_no_admin_on_a_network_ntfs_share_when_asked_for_the_elevation_banner_then_it_is_hidden_because_elevating_would_not_help()
    {
        var coordinator = new ScanCoordinator(isAdministrator: false, _walk, _fast);

        Assert.IsFalse(coordinator.ShowElevationBanner(Volume(@"Z:\", "NTFS") with { Kind = VolumeKind.Network }));
    }

    [TestMethod]
    [DataRow(@"C:\", true)]
    [DataRow("C:", true)]
    [DataRow(@"t:\", true)]
    [DataRow(@"C:\Users\", false)]
    [DataRow(@"\\server\share\", false)]
    [DataRow(@"\\?\Volume{0}\", false)]
    [DataRow("", false)]
    public void given_a_volume_root_when_checked_then_only_drive_letter_roots_qualify(string rootPath, bool expected)
    {
        Assert.AreEqual(expected, ScanCoordinator.IsDriveLetterRoot(rootPath));
    }

    private static VolumeInfo Volume(string rootPath, string fileSystem) =>
        new(rootPath, "", fileSystem, VolumeKind.Fixed, 0, 0, "");
}
