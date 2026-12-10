using System.Globalization;
using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class VolumePickerViewModelTests
{
    private static readonly VolumeInfo SystemDisk =
        new(@"C:\", "Local Disk", "NTFS", VolumeKind.Fixed, 1000L * 1024 * 1024 * 1024, 250L * 1024 * 1024 * 1024, "NTFS-1A2B3C4D");

    private static readonly VolumeInfo UsbStick =
        new(@"E:\", "STICK", "exFAT", VolumeKind.Removable, 64L * 1024 * 1024 * 1024, 48L * 1024 * 1024 * 1024, "exFAT-5E6F7081");

    private CultureInfo _originalCulture = CultureInfo.CurrentCulture;

    [TestInitialize]
    public void UseInvariantCulture()
    {
        _originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    [TestCleanup]
    public void RestoreCulture() => CultureInfo.CurrentCulture = _originalCulture;

    private static Mock<IVolumeProvider> Provider(params VolumeInfo[] volumes)
    {
        var provider = new Mock<IVolumeProvider>();
        provider.Setup(p => p.GetVolumes()).Returns(volumes);
        return provider;
    }

    private static async Task<VolumePickerViewModel> LoadedPicker(Mock<IVolumeProvider> provider)
    {
        var picker = new VolumePickerViewModel(provider.Object);
        await picker.ReloadAsync();
        return picker;
    }

    [TestMethod]
    public async Task given_two_ready_volumes_when_the_picker_loads_then_both_are_listed_with_their_details()
    {
        var picker = await LoadedPicker(Provider(SystemDisk, UsbStick));

        Assert.HasCount(2, picker.Volumes);
        var disk = picker.Volumes[0];
        Assert.AreSame(SystemDisk, disk.Volume);
        Assert.AreEqual(@"C:\", disk.RootPath);
        Assert.AreEqual("Local Disk", disk.Label);
        Assert.AreEqual("Fixed", disk.KindText);
        Assert.AreEqual("NTFS", disk.FileSystem);
        Assert.AreEqual("750 GB", disk.UsedText);
        Assert.AreEqual("250 GB", disk.FreeText);
        Assert.AreEqual(0.75, disk.UsedFraction, 1e-9);
        Assert.AreEqual("Removable", picker.Volumes[1].KindText);
    }

    [TestMethod]
    public async Task given_a_volume_with_no_reported_size_when_listed_then_its_used_fraction_is_zero()
    {
        var empty = SystemDisk with { TotalBytes = 0, FreeBytes = 0 };

        var picker = await LoadedPicker(Provider(empty));

        Assert.AreEqual(0, picker.Volumes[0].UsedFraction);
        Assert.AreEqual("0 bytes", picker.Volumes[0].UsedText);
    }

    [TestMethod]
    public async Task given_a_drive_was_plugged_in_when_reload_runs_then_the_list_shows_it()
    {
        var provider = Provider(SystemDisk);
        var picker = await LoadedPicker(provider);
        provider.Setup(p => p.GetVolumes()).Returns([SystemDisk, UsbStick]);

        await picker.ReloadCommand.ExecuteAsync(null);

        CollectionAssert.AreEqual(new[] { @"C:\", @"E:\" }, picker.Volumes.Select(v => v.RootPath).ToArray());
    }

    [TestMethod]
    public void given_a_volume_when_scan_volume_runs_then_the_scan_root_is_the_drive_root()
    {
        var picker = new VolumePickerViewModel(Provider(UsbStick).Object);
        ScanRoot? chosen = null;
        picker.ScanRootChosen += (_, root) => chosen = root;

        picker.ScanVolumeCommand.Execute(UsbStick);

        Assert.AreEqual(new ScanRoot(@"E:\", UsbStick), chosen);
    }

    [TestMethod]
    public void given_a_folder_when_scan_folder_runs_then_the_scan_root_is_that_folder_on_its_volume()
    {
        var provider = Provider(SystemDisk, UsbStick);
        provider.Setup(p => p.GetVolumeFor(@"E:\Photos\2025")).Returns(UsbStick);
        var picker = new VolumePickerViewModel(provider.Object);
        ScanRoot? chosen = null;
        picker.ScanRootChosen += (_, root) => chosen = root;

        picker.ScanFolderCommand.Execute(@"E:\Photos\2025");

        Assert.AreEqual(new ScanRoot(@"E:\Photos\2025", UsbStick), chosen);
    }

    [TestMethod]
    public void given_no_volume_when_asked_then_scan_volume_cannot_run()
    {
        var picker = new VolumePickerViewModel(Provider(SystemDisk).Object);

        Assert.IsFalse(picker.ScanVolumeCommand.CanExecute(null));
        Assert.IsTrue(picker.ScanVolumeCommand.CanExecute(SystemDisk));
    }

    [TestMethod]
    public async Task given_the_picker_when_a_volume_is_selected_then_scan_volume_is_asked_to_check_again()
    {
        var picker = await LoadedPicker(Provider(SystemDisk));
        var raised = false;
        picker.ScanVolumeCommand.CanExecuteChanged += (_, _) => raised = true;

        picker.SelectedVolume = picker.Volumes[0];

        Assert.IsTrue(raised);
    }

    [TestMethod]
    [DataRow(VolumeKind.Fixed, "Fixed")]
    [DataRow(VolumeKind.Removable, "Removable")]
    [DataRow(VolumeKind.Network, "Network")]
    [DataRow(VolumeKind.CdRom, "CD/DVD")]
    [DataRow(VolumeKind.Ram, "RAM disk")]
    [DataRow(VolumeKind.Unknown, "Unknown")]
    public void given_a_volume_kind_when_shown_then_it_reads_as_plain_words(VolumeKind kind, string expected)
    {
        Assert.AreEqual(expected, new VolumeViewModel(SystemDisk with { Kind = kind }).KindText);
    }
}
