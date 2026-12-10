using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

[TestClass]
public sealed class ScannerChoiceTests
{
    [TestMethod]
    public void given_not_administrator_on_ntfs_when_choosing_then_walk_scan_is_used()
    {
        Assert.IsInstanceOfType<WalkScanner>(ScannerChoice.For(Volume(@"C:\", "NTFS"), isAdministrator: false));
    }

    [TestMethod]
    public void given_administrator_on_ntfs_when_choosing_then_fast_scan_is_used()
    {
        Assert.IsInstanceOfType<FastScanner>(ScannerChoice.For(Volume(@"C:\", "NTFS"), isAdministrator: true));
    }

    [TestMethod]
    [DataRow("FAT32")]
    [DataRow("exFAT")]
    [DataRow("ReFS")]
    public void given_administrator_on_another_file_system_when_choosing_then_walk_scan_is_used(string fileSystem)
    {
        Assert.IsInstanceOfType<WalkScanner>(ScannerChoice.For(Volume(@"E:\", fileSystem), isAdministrator: true));
    }

    [TestMethod]
    [DataRow(VolumeKind.Network)]
    [DataRow(VolumeKind.CdRom)]
    [DataRow(VolumeKind.Ram)]
    [DataRow(VolumeKind.Unknown)]
    public void given_administrator_on_an_ntfs_volume_that_is_not_local_when_choosing_then_walk_scan_is_used(VolumeKind kind)
    {
        var mappedShare = Volume(@"Z:\", "NTFS") with { Kind = kind };

        Assert.IsInstanceOfType<WalkScanner>(ScannerChoice.For(mappedShare, isAdministrator: true));
    }

    [TestMethod]
    [DataRow(@"C:\Mounts\Data\")]
    [DataRow(@"\\server\share\")]
    public void given_administrator_on_ntfs_without_a_drive_letter_when_choosing_then_walk_scan_is_used(string rootPath)
    {
        Assert.IsInstanceOfType<WalkScanner>(ScannerChoice.For(Volume(rootPath, "NTFS"), isAdministrator: true));
    }

    [TestMethod]
    [DataRow(@"t:\", @"\\.\T:")]
    [DataRow("C:", @"\\.\C:")]
    [DataRow(@"C:\Users\", null)]
    [DataRow(@"\\?\Volume{0}\", null)]
    public void given_volume_root_when_device_path_is_asked_then_drive_letters_map_to_the_raw_volume(string rootPath, string? expected)
    {
        Assert.AreEqual(expected, NtfsVolumeReader.DevicePath(rootPath));
    }

    private static VolumeInfo Volume(string rootPath, string fileSystem) =>
        new(rootPath, "", fileSystem, VolumeKind.Fixed, 0, 0, "");
}
