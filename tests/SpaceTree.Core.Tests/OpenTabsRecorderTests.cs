using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class OpenTabsRecorderTests
{
    private string _folder = null!;
    private SettingsStore _store = null!;

    [TestInitialize]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "SpaceTreeOpenTabsTests", Guid.NewGuid().ToString("N"));
        _store = new SettingsStore(_folder);
    }

    [TestCleanup]
    public void TearDown()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static ScanRoot RootOn(string rootPath, string indexKey, string? path = null) =>
        new(path ?? rootPath, new VolumeInfo(rootPath, "", "NTFS", VolumeKind.Fixed, 0, 0, indexKey));

    private static VolumeTabViewModel Open(VolumeTabsViewModel tabs, ScanRoot root) => tabs.Open(root, _ => new TreeViewModel());

    [TestMethod]
    public void given_open_tabs_when_saved_then_they_are_stored_in_tab_order_with_the_selection()
    {
        var tabs = new VolumeTabsViewModel();
        var recorder = new OpenTabsRecorder(_store, []);
        Open(tabs, RootOn(@"C:\", "C"));
        Open(tabs, RootOn(@"E:\", "E", @"E:\Photos"));
        tabs.SelectedTab = tabs.Tabs[0];

        recorder.Save(tabs);

        var settings = _store.Load();
        CollectionAssert.AreEqual(new[] { new OpenVolume("C", @"C:\"), new OpenVolume("E", @"E:\Photos") }, settings.OpenVolumes.ToArray());
        Assert.AreEqual("C", settings.SelectedIndexKey);
    }

    [TestMethod]
    public void given_volumes_not_restored_when_saved_then_they_stay_after_the_open_tabs()
    {
        var tabs = new VolumeTabsViewModel();
        var recorder = new OpenTabsRecorder(_store, [new OpenVolume("USB", @"E:\")]);
        Open(tabs, RootOn(@"C:\", "C"));

        recorder.Save(tabs);

        CollectionAssert.AreEqual(new[] { new OpenVolume("C", @"C:\"), new OpenVolume("USB", @"E:\") }, _store.Load().OpenVolumes.ToArray());
    }

    [TestMethod]
    public void given_a_remembered_volume_when_it_is_opened_and_closed_then_it_is_forgotten()
    {
        var tabs = new VolumeTabsViewModel();
        var recorder = new OpenTabsRecorder(_store, [new OpenVolume("USB", @"E:\")]);
        var usb = Open(tabs, RootOn(@"F:\", "USB"));
        recorder.Save(tabs);

        tabs.Close(usb);
        recorder.Save(tabs);

        Assert.IsEmpty(_store.Load().OpenVolumes);
        Assert.IsNull(_store.Load().SelectedIndexKey);
    }

    [TestMethod]
    public void given_other_settings_when_tabs_are_saved_then_they_are_kept()
    {
        _store.Save(new AppSettings { PaneOpen = false, LiveUpdates = true });
        var tabs = new VolumeTabsViewModel();
        Open(tabs, RootOn(@"C:\", "C"));

        new OpenTabsRecorder(_store, []).Save(tabs);

        Assert.IsFalse(_store.Load().PaneOpen);
        Assert.IsTrue(_store.Load().LiveUpdates);
    }

    [TestMethod]
    public void given_a_loaded_tree_when_opened_then_the_tab_shows_it()
    {
        var tabs = new VolumeTabsViewModel();
        var view = new TreeViewModel();

        var tab = tabs.Open(RootOn(@"C:\", "C"), view);

        Assert.AreSame(view, tab.View);
        Assert.AreSame(tab, tabs.SelectedTab);
    }
}
