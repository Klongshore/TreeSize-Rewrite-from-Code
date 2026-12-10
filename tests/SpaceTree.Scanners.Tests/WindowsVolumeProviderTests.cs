using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

[TestClass]
public sealed class WindowsVolumeProviderTests
{
    private readonly WindowsVolumeProvider _provider = new();

    [TestMethod]
    [DataRow(DriveType.Fixed, VolumeKind.Fixed)]
    [DataRow(DriveType.Removable, VolumeKind.Removable)]
    [DataRow(DriveType.Network, VolumeKind.Network)]
    [DataRow(DriveType.CDRom, VolumeKind.CdRom)]
    [DataRow(DriveType.Ram, VolumeKind.Ram)]
    [DataRow(DriveType.Unknown, VolumeKind.Unknown)]
    [DataRow(DriveType.NoRootDirectory, VolumeKind.Unknown)]
    public void given_a_drive_type_when_mapped_then_the_matching_volume_kind_is_returned(DriveType type, VolumeKind expected)
    {
        Assert.AreEqual(expected, WindowsVolumeProvider.ToVolumeKind(type));
    }

    [TestMethod]
    public void given_a_fixed_drive_without_a_label_when_described_then_it_is_called_local_disk()
    {
        Assert.AreEqual("Local Disk", WindowsVolumeProvider.DisplayLabel("", VolumeKind.Fixed));
        Assert.AreEqual("", WindowsVolumeProvider.DisplayLabel("", VolumeKind.Removable));
        Assert.AreEqual("Data", WindowsVolumeProvider.DisplayLabel("Data", VolumeKind.Fixed));
    }

    [TestMethod]
    public void given_this_computer_when_volumes_are_listed_then_the_system_drive_is_there_with_its_details()
    {
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory)!;

        var system = _provider.GetVolumes().Single(v => string.Equals(v.RootPath, systemRoot, StringComparison.OrdinalIgnoreCase));

        Assert.AreEqual(VolumeKind.Fixed, system.Kind);
        Assert.IsFalse(string.IsNullOrEmpty(system.FileSystem));
        Assert.IsGreaterThan(0L, system.TotalBytes);
        Assert.IsTrue(system.FreeBytes >= 0 && system.FreeBytes <= system.TotalBytes);
    }

    [TestMethod]
    public void given_this_computer_when_volumes_are_listed_then_no_index_key_contains_its_drive_letter()
    {
        var volumes = _provider.GetVolumes();

        Assert.IsNotEmpty(volumes);
        foreach (var volume in volumes)
        {
            StringAssert.StartsWith(volume.IndexKey, volume.FileSystem + "-");
            Assert.DoesNotContain(":", volume.IndexKey, volume.RootPath);
            Assert.DoesNotContain(@"\", volume.IndexKey, volume.RootPath);
        }
    }

    [TestMethod]
    public void given_a_folder_when_its_volume_is_looked_up_then_it_is_the_drive_holding_it()
    {
        var folder = Path.GetTempPath();
        var expectedRoot = Path.GetPathRoot(folder)!;
        var listed = _provider.GetVolumes().Single(v => string.Equals(v.RootPath, expectedRoot, StringComparison.OrdinalIgnoreCase));

        var volume = _provider.GetVolumeFor(folder);

        Assert.AreEqual(listed.RootPath, volume.RootPath, ignoreCase: true);
        Assert.AreEqual(listed.IndexKey, volume.IndexKey);
        Assert.AreEqual(listed.FileSystem, volume.FileSystem);
    }
}
