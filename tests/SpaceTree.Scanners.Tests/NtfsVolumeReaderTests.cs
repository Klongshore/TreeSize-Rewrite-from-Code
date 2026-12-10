namespace SpaceTree.Scanners.Tests;

[TestClass]
public sealed class NtfsVolumeReaderTests
{
    [TestMethod]
    [DataRow(@"t:\", @"\\.\T:")]
    [DataRow("C:", @"\\.\C:")]
    [DataRow(@"C:\Users\", null)]
    [DataRow(@"\\?\Volume{0}\", null)]
    public void given_volume_root_when_device_path_is_asked_then_drive_letters_map_to_the_raw_volume(string rootPath, string? expected)
    {
        Assert.AreEqual(expected, NtfsVolumeReader.DevicePath(rootPath));
    }
}
