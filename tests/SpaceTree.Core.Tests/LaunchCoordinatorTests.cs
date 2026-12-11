using System.Globalization;
using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class LaunchCoordinatorTests
{
    private const string UsbKey = "FAT32-1234ABCD";
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan NoLimit = TimeSpan.MaxValue;
    private static readonly VolumeInfo UsbAtE = new(@"E:\", "USB", "FAT32", VolumeKind.Removable, 0, 0, UsbKey);
    private static readonly VolumeInfo UsbAtF = UsbAtE with { RootPath = @"F:\" };
    private static readonly VolumeInfo SystemDrive = new(@"C:\", "Windows", "NTFS", VolumeKind.Fixed, 0, 0, "NTFS-C0FFEE");

    private string _folder = null!;
    private DateTimeOffset _now;
    private Mock<TimeProvider> _clock = null!;
    private Mock<IVolumeProvider> _volumes = null!;
    private Mock<IScanner> _scanner = null!;
    private IndexStore _store = null!;
    private CultureInfo _originalCulture = CultureInfo.CurrentCulture;

    [TestInitialize]
    public void SetUp()
    {
        _originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        _folder = Path.Combine(Path.GetTempPath(), "SpaceTreeLaunchTests", Guid.NewGuid().ToString("N"));
        _now = Start;
        _clock = new Mock<TimeProvider>();
        _clock.Setup(c => c.GetUtcNow()).Returns(() => _now);
        _clock.Setup(c => c.LocalTimeZone).Returns(TimeZoneInfo.Utc);
        _volumes = new Mock<IVolumeProvider>();
        _volumes.Setup(v => v.GetVolumes()).Returns([SystemDrive, UsbAtE]);
        _scanner = new Mock<IScanner>();
        _store = new IndexStore(_folder, _clock.Object);
    }

    [TestCleanup]
    public void TearDown()
    {
        CultureInfo.CurrentCulture = _originalCulture;
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private LaunchCoordinator CreateCoordinator() => new(_store, _volumes.Object, _ => _scanner.Object, _clock.Object);

    private static ItemRecord Folder(ulong id, ulong parentId, string name) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size) =>
        new(id, parentId, name, size, size, Modified, ItemFlags.None, 0);

    private static ItemRecord[] PhotosRecords(string root = @"E:\Photos") =>
        [Folder(1, 0, root), File(2, 1, "a.jpg", 100), File(3, 1, "b.jpg", 200)];

    private void SaveIndex(string key, string scanRootPath, params ItemRecord[] records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        _store.Save(builder.Build(), new IndexHeader(key, scanRootPath, ScanKind.Walk, _now.UtcDateTime, null, 0));
    }

    /// <summary>The scanner sends <paramref name="records"/>, then ends with the given outcome.</summary>
    private void ScannerFinds(bool completed, params ItemRecord[] records) =>
        _scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                foreach (var record in records)
                {
                    sink.Add(record);
                }

                return Task.FromResult(new ScanOutcome(ScanKind.Walk, completed, null));
            });

    private static string[] Names(TreeViewModel viewModel) => viewModel.Rows.Select(r => r.Name).ToArray();

    private string[]? IndexedNames(string key) =>
        _store.TryLoad(key, out var tree, out _) ? new TreeViewModel(tree).Rows.Select(r => r.Name).ToArray() : null;

    // ---- Launch ----

    [TestMethod]
    public void given_no_index_when_launched_then_picker_is_shown()
    {
        var plan = CreateCoordinator().Plan(scanRootArgument: null);

        Assert.IsInstanceOfType<LaunchPlan.ShowPicker>(plan);
    }

    [TestMethod]
    public void given_scan_root_argument_when_launched_then_that_path_is_scanned_even_with_an_index()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());

        var plan = CreateCoordinator().Plan(@"D:\Work");

        Assert.AreEqual(new LaunchPlan.Scan(@"D:\Work"), plan);
    }

    [TestMethod]
    public void given_index_whose_volume_is_present_when_launched_then_it_is_shown_stale()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        _now = Start.AddHours(3);

        var plan = CreateCoordinator().Plan(scanRootArgument: null);

        var shown = Assert.IsInstanceOfType<LaunchPlan.ShowIndex>(plan);
        Assert.AreEqual(new ScanRoot(@"E:\Photos", UsbAtE), shown.ScanRoot);
        CollectionAssert.AreEqual(new[] { @"E:\Photos", "b.jpg", "a.jpg" }, Names(shown.View));
        Assert.AreEqual("Showing results from 06/01/2026 12:00, updating…", shown.View.Banner);
    }

    [TestMethod]
    public void given_index_whose_volume_is_absent_when_launched_then_picker_is_shown()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        _volumes.Setup(v => v.GetVolumes()).Returns([SystemDrive]);

        var plan = CreateCoordinator().Plan(scanRootArgument: null);

        Assert.IsInstanceOfType<LaunchPlan.ShowPicker>(plan);
    }

    [TestMethod]
    public void given_two_indexes_when_launched_then_the_most_recently_used_one_is_shown()
    {
        SaveIndex("NTFS-C0FFEE", @"C:\", Folder(1, 0, @"C:\"));
        _now = Start.AddMinutes(1);
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());

        var plan = CreateCoordinator().Plan(scanRootArgument: null);

        Assert.AreEqual(UsbKey, Assert.IsInstanceOfType<LaunchPlan.ShowIndex>(plan).ScanRoot.Volume.IndexKey);
    }

    [TestMethod]
    public void given_volume_back_under_another_drive_letter_when_launched_then_its_index_is_shown_for_the_new_letter()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        _volumes.Setup(v => v.GetVolumes()).Returns([SystemDrive, UsbAtF]);

        var plan = CreateCoordinator().Plan(scanRootArgument: null);

        Assert.AreEqual(new ScanRoot(@"F:\Photos", UsbAtF), Assert.IsInstanceOfType<LaunchPlan.ShowIndex>(plan).ScanRoot);
    }

    [TestMethod]
    public void given_volume_back_under_another_drive_letter_when_launched_then_the_stale_tree_shows_the_new_letter()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        _volumes.Setup(v => v.GetVolumes()).Returns([SystemDrive, UsbAtF]);

        var plan = CreateCoordinator().Plan(scanRootArgument: null);

        var view = Assert.IsInstanceOfType<LaunchPlan.ShowIndex>(plan).View;
        Assert.AreEqual(@"F:\Photos", view.Rows[0].Name);
        Assert.AreEqual(@"F:\Photos\a.jpg", view.Rows.Single(r => r.Name == "a.jpg").Item.FullPath);
    }

    [TestMethod]
    public void given_index_saved_through_a_folder_mount_when_launched_then_its_path_is_kept()
    {
        // The Volume is mounted both as E:\ and in the folder C:\Mounts\Data\; the Index was saved through the folder.
        SaveIndex(UsbKey, @"C:\Mounts\Data\Photos", PhotosRecords(@"C:\Mounts\Data\Photos"));
        _volumes.Setup(v => v.GetVolumeFor(@"C:\Mounts\Data\Photos")).Returns(UsbAtE with { RootPath = @"C:\Mounts\Data\" });

        var plan = CreateCoordinator().Plan(scanRootArgument: null);

        Assert.AreEqual(@"C:\Mounts\Data\Photos", Assert.IsInstanceOfType<LaunchPlan.ShowIndex>(plan).ScanRoot.Path);
    }

    [TestMethod]
    public void given_index_unused_for_more_than_90_days_when_launched_then_it_is_deleted_and_picker_shown()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        _now = Start.AddDays(91);

        var plan = CreateCoordinator().Plan(scanRootArgument: null);

        Assert.IsInstanceOfType<LaunchPlan.ShowPicker>(plan);
        Assert.IsFalse(System.IO.File.Exists(Path.Combine(_folder, UsbKey + ".stidx")));
    }

    [TestMethod]
    public void given_index_used_89_days_ago_when_launched_then_it_is_kept()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        _now = Start.AddDays(89);

        var plan = CreateCoordinator().Plan(scanRootArgument: null);

        Assert.IsInstanceOfType<LaunchPlan.ShowIndex>(plan);
    }

    // ---- Background update of a Stale view ----

    [TestMethod]
    public async Task given_stale_view_when_background_scan_still_running_then_banner_says_updating()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        var shown = (LaunchPlan.ShowIndex)CreateCoordinator().Plan(scanRootArgument: null);
        var outcome = new TaskCompletionSource<ScanOutcome>();
        _scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(outcome.Task);

        var update = CreateCoordinator().UpdateAsync(shown.View, shown.ScanRoot, CancellationToken.None);

        Assert.IsTrue(shown.View.IsStale);
        Assert.AreEqual("Showing results from 06/01/2026 12:00, updating…", shown.View.Banner);
        outcome.SetResult(new ScanOutcome(ScanKind.Walk, false, null));
        await update;
    }

    [TestMethod]
    public async Task given_stale_view_when_background_scan_completes_then_its_tree_replaces_the_stale_one_and_banner_clears()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        var coordinator = CreateCoordinator();
        var shown = (LaunchPlan.ShowIndex)coordinator.Plan(scanRootArgument: null);
        ScannerFinds(completed: true, Folder(1, 0, @"E:\Photos"), File(2, 1, "c.jpg", 300));

        await coordinator.UpdateAsync(shown.View, shown.ScanRoot, CancellationToken.None);

        Assert.IsFalse(shown.View.IsStale);
        Assert.IsNull(shown.View.Banner);
        CollectionAssert.AreEqual(new[] { @"E:\Photos", "c.jpg" }, Names(shown.View));
    }

    [TestMethod]
    public async Task given_stale_view_when_background_scan_completes_then_its_tree_is_saved_as_the_index()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        var coordinator = CreateCoordinator();
        var shown = (LaunchPlan.ShowIndex)coordinator.Plan(scanRootArgument: null);
        ScannerFinds(completed: true, Folder(1, 0, @"E:\Photos"), File(2, 1, "c.jpg", 300));

        await coordinator.UpdateAsync(shown.View, shown.ScanRoot, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { @"E:\Photos", "c.jpg" }, IndexedNames(UsbKey));
    }

    [TestMethod]
    public async Task given_stale_view_when_background_scan_cancelled_then_stale_tree_stays_with_update_failed_and_index_unchanged()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        var coordinator = CreateCoordinator();
        var shown = (LaunchPlan.ShowIndex)coordinator.Plan(scanRootArgument: null);
        ScannerFinds(completed: false, Folder(1, 0, @"E:\Photos"), File(2, 1, "c.jpg", 300));

        await coordinator.UpdateAsync(shown.View, shown.ScanRoot, CancellationToken.None);

        Assert.AreEqual("Showing results from 06/01/2026 12:00: update failed", shown.View.Banner);
        CollectionAssert.AreEqual(new[] { @"E:\Photos", "b.jpg", "a.jpg" }, Names(shown.View));
        CollectionAssert.AreEqual(new[] { @"E:\Photos", "b.jpg", "a.jpg" }, IndexedNames(UsbKey));
    }

    [TestMethod]
    public async Task given_stale_view_when_background_scan_throws_then_banner_says_update_failed()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        var coordinator = CreateCoordinator();
        var shown = (LaunchPlan.ShowIndex)coordinator.Plan(scanRootArgument: null);
        _scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("The device is not ready."));

        await coordinator.UpdateAsync(shown.View, shown.ScanRoot, CancellationToken.None);

        Assert.AreEqual("Showing results from 06/01/2026 12:00: update failed", shown.View.Banner);
    }

    // ---- Saving live Scans ----

    [TestMethod]
    public async Task given_completed_scan_when_saved_then_it_becomes_the_volumes_index()
    {
        var root = new ScanRoot(@"E:\Photos", UsbAtE);
        ScannerFinds(completed: true, PhotosRecords());
        var viewModel = new TreeViewModel();
        await viewModel.ScanAsync(_scanner.Object, root);
        viewModel.ApplyPendingRecords(NoLimit);

        var saved = await CreateCoordinator().SaveIfCompletedAsync(viewModel, root);

        Assert.IsTrue(saved);
        Assert.IsTrue(_store.TryLoad(UsbKey, out _, out var header));
        Assert.AreEqual(@"E:\Photos", header.ScanRootPath);
        CollectionAssert.AreEqual(new[] { @"E:\Photos", "b.jpg", "a.jpg" }, IndexedNames(UsbKey));
    }

    [TestMethod]
    public async Task given_cancelled_scan_when_saved_then_nothing_is_saved()
    {
        var root = new ScanRoot(@"E:\Photos", UsbAtE);
        ScannerFinds(completed: false, PhotosRecords());
        var viewModel = new TreeViewModel();
        await viewModel.ScanAsync(_scanner.Object, root);
        viewModel.ApplyPendingRecords(NoLimit);

        var saved = await CreateCoordinator().SaveIfCompletedAsync(viewModel, root);

        Assert.IsFalse(saved);
        Assert.IsNull(IndexedNames(UsbKey));
    }

    [TestMethod]
    public async Task given_scan_whose_last_records_are_not_yet_applied_when_saved_then_nothing_is_saved()
    {
        var root = new ScanRoot(@"E:\Photos", UsbAtE);
        ScannerFinds(completed: true, PhotosRecords());
        var viewModel = new TreeViewModel();
        await viewModel.ScanAsync(_scanner.Object, root);

        var saved = await CreateCoordinator().SaveIfCompletedAsync(viewModel, root);

        Assert.IsFalse(saved);
        Assert.IsNull(IndexedNames(UsbKey));
    }

    [TestMethod]
    public async Task given_tree_changed_right_after_saving_when_written_then_index_holds_the_tree_as_it_was_when_saving_started()
    {
        var root = new ScanRoot(@"E:\Photos", UsbAtE);
        ScannerFinds(completed: true, PhotosRecords());
        var viewModel = new TreeViewModel();
        await viewModel.ScanAsync(_scanner.Object, root);
        viewModel.ApplyPendingRecords(NoLimit);

        var saving = CreateCoordinator().SaveIfCompletedAsync(viewModel, root);
        viewModel.RemoveItems([viewModel.Tree!.Root.Children!.First()]);
        await saving;

        Assert.HasCount(3, IndexedNames(UsbKey)!);
    }

    [TestMethod]
    public async Task given_refreshed_tree_when_saved_then_index_keeps_the_original_journal_position_and_date()
    {
        var root = new ScanRoot(@"E:\Photos", UsbAtE);
        var journal = new JournalPosition(7, 99);
        var scannedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var tree = new ItemTreeBuilder();
        foreach (var record in PhotosRecords())
        {
            tree.Add(record);
        }

        _store.Save(tree.Build(), new IndexHeader(UsbKey, root.Path, ScanKind.Fast, scannedAt, journal, 0));
        var view = new TreeViewModel(_store.TryLoad(UsbKey, out var loaded, out _) ? loaded : throw new AssertFailedException());
        view.RemoveItems([view.Tree!.Root.Children!.First()]);

        var saved = await CreateCoordinator().SaveRefreshedAsync(view, root);

        Assert.IsTrue(saved);
        Assert.IsTrue(_store.TryLoad(UsbKey, out _, out var header));
        Assert.AreEqual(journal, header.Journal);
        Assert.AreEqual(scannedAt, header.ScannedAtUtc);
        Assert.AreEqual(ScanKind.Fast, header.ScanKind);
        Assert.HasCount(2, IndexedNames(UsbKey)!);
    }

    [TestMethod]
    public async Task given_stale_view_or_no_index_when_refresh_saved_then_nothing_is_saved()
    {
        var root = new ScanRoot(@"E:\Photos", UsbAtE);
        var builder = new ItemTreeBuilder();
        foreach (var record in PhotosRecords())
        {
            builder.Add(record);
        }

        var view = new TreeViewModel(builder.Build());

        Assert.IsFalse(await CreateCoordinator().SaveRefreshedAsync(view, root));

        view.MarkStale(DateTimeOffset.Now);
        Assert.IsFalse(await CreateCoordinator().SaveRefreshedAsync(view, root));
        Assert.IsNull(IndexedNames(UsbKey));
    }

    // ---- Restoring the tabs of the last session ----

    private const string DataKey = "NTFS-DA7A";
    private static readonly VolumeInfo DataDrive = new(@"D:\", "Data", "NTFS", VolumeKind.Fixed, 0, 0, DataKey);

    private void ThreeVolumesWithIndexes()
    {
        _volumes.Setup(v => v.GetVolumes()).Returns([SystemDrive, DataDrive, UsbAtE]);
        SaveIndex("NTFS-C0FFEE", @"C:\", Folder(1, 0, @"C:\"), File(2, 1, "c.bin", 1));
        SaveIndex(DataKey, @"D:\", Folder(1, 0, @"D:\"), File(2, 1, "d.bin", 1));
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
    }

    private static AppSettings Saved(string? selected, params (string Key, string Path)[] volumes) =>
        new() { OpenVolumes = [.. volumes.Select(v => new OpenVolume(v.Key, v.Path))], SelectedIndexKey = selected };

    [TestMethod]
    public void given_saved_tabs_when_session_is_planned_then_they_are_restored_stale_in_saved_order()
    {
        ThreeVolumesWithIndexes();

        var plan = CreateCoordinator().PlanSession(Saved(UsbKey, (UsbKey, @"E:\Photos"), ("NTFS-C0FFEE", @"C:\")), null);

        CollectionAssert.AreEqual(new[] { @"E:\Photos", @"C:\" }, plan.Tabs.Select(t => t.ScanRoot.Path).ToArray());
        Assert.IsTrue(plan.Tabs.All(t => t.View.IsStale));
        Assert.AreEqual(UsbKey, plan.Tabs[0].Header.IndexKey);
        Assert.IsNull(plan.FallbackPlan);
        Assert.IsEmpty(plan.NotRestored);
    }

    [TestMethod]
    public void given_remembered_tab_when_session_is_planned_then_it_is_selected_else_the_first()
    {
        ThreeVolumesWithIndexes();
        var saved = new[] { (UsbKey, @"E:\Photos"), ("NTFS-C0FFEE", @"C:\") };

        Assert.AreEqual("NTFS-C0FFEE", CreateCoordinator().PlanSession(Saved("NTFS-C0FFEE", saved), null).SelectedIndexKey);
        Assert.AreEqual(UsbKey, CreateCoordinator().PlanSession(Saved(DataKey, saved), null).SelectedIndexKey);
        Assert.AreEqual(UsbKey, CreateCoordinator().PlanSession(Saved(null, saved), null).SelectedIndexKey);
    }

    [TestMethod]
    public void given_a_missing_volume_when_session_is_planned_then_it_is_skipped_but_remembered()
    {
        ThreeVolumesWithIndexes();
        _volumes.Setup(v => v.GetVolumes()).Returns([SystemDrive]);

        var plan = CreateCoordinator().PlanSession(Saved(UsbKey, (UsbKey, @"E:\Photos"), ("NTFS-C0FFEE", @"C:\")), null);

        CollectionAssert.AreEqual(new[] { @"C:\" }, plan.Tabs.Select(t => t.ScanRoot.Path).ToArray());
        Assert.AreEqual("NTFS-C0FFEE", plan.SelectedIndexKey);
        CollectionAssert.AreEqual(new[] { new OpenVolume(UsbKey, @"E:\Photos") }, plan.NotRestored.ToArray());
    }

    [TestMethod]
    public void given_a_missing_or_bad_index_when_session_is_planned_then_that_tab_is_skipped()
    {
        ThreeVolumesWithIndexes();
        System.IO.File.WriteAllText(Directory.GetFiles(_folder, "*" + DataKey + "*", SearchOption.AllDirectories).First(), "not an index");

        var plan = CreateCoordinator().PlanSession(
            Saved(null, ("NTFS-C0FFEE", @"C:\"), (DataKey, @"D:\"), ("NTFS-NOINDEX", @"F:\")), null);

        CollectionAssert.AreEqual(new[] { @"C:\" }, plan.Tabs.Select(t => t.ScanRoot.Path).ToArray());
        CollectionAssert.AreEquivalent(new[] { DataKey, "NTFS-NOINDEX" }, plan.NotRestored.Select(o => o.IndexKey).ToArray());
    }

    [TestMethod]
    public void given_a_volume_back_under_another_letter_when_session_is_planned_then_the_scan_root_follows()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        _volumes.Setup(v => v.GetVolumes()).Returns([SystemDrive, UsbAtF]);

        var plan = CreateCoordinator().PlanSession(Saved(UsbKey, (UsbKey, @"E:\Photos")), null);

        Assert.AreEqual(@"F:\Photos", plan.Tabs.Single().ScanRoot.Path);
        Assert.AreEqual(@"F:\Photos", plan.Tabs.Single().View.Rows[0].Name);
    }

    [TestMethod]
    public void given_nothing_restorable_when_session_is_planned_then_it_falls_back_to_the_most_recent_index_or_the_picker()
    {
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());

        var withIndex = CreateCoordinator().PlanSession(Saved(null, ("NTFS-GONE", @"Z:\")), null);
        _volumes.Setup(v => v.GetVolumes()).Returns([SystemDrive]);
        var withoutIndex = CreateCoordinator().PlanSession(new AppSettings(), null);

        Assert.IsEmpty(withIndex.Tabs);
        Assert.IsInstanceOfType<LaunchPlan.ShowIndex>(withIndex.FallbackPlan);
        Assert.IsInstanceOfType<LaunchPlan.ShowPicker>(withoutIndex.FallbackPlan);
    }

    [TestMethod]
    public void given_a_scan_root_argument_when_session_is_planned_then_nothing_is_restored_and_the_saved_tabs_are_kept()
    {
        ThreeVolumesWithIndexes();

        var plan = CreateCoordinator().PlanSession(Saved(UsbKey, (UsbKey, @"E:\Photos")), @"D:\Work");

        Assert.IsEmpty(plan.Tabs);
        Assert.AreEqual(new LaunchPlan.Scan(@"D:\Work"), plan.FallbackPlan);
        Assert.HasCount(1, plan.NotRestored);
    }

    [TestMethod]
    public void given_an_old_index_when_session_is_planned_then_it_is_deleted_and_not_restored()
    {
        ThreeVolumesWithIndexes();
        _now = Start.AddDays(91);
        SaveIndex(UsbKey, @"E:\Photos", PhotosRecords());
        _now = Start.AddDays(92);

        var plan = CreateCoordinator().PlanSession(Saved(null, ("NTFS-C0FFEE", @"C:\"), (UsbKey, @"E:\Photos")), null);

        CollectionAssert.AreEqual(new[] { @"E:\Photos" }, plan.Tabs.Select(t => t.ScanRoot.Path).ToArray());
        Assert.IsNull(IndexedNames("NTFS-C0FFEE"));
    }

    [TestMethod]
    public async Task given_restored_tabs_when_they_are_updated_in_order_then_the_selected_one_goes_first_then_left_to_right()
    {
        ThreeVolumesWithIndexes();
        var queue = new ScanQueue();
        var ran = new List<string>();
        _scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot root, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                Assert.AreEqual(root.Path, ((RestoredTab)queue.RunningOwner!).ScanRoot.Path);
                ran.Add(root.Path);
                sink.Add(Folder(1, 0, root.Path));
                return Task.FromResult(new ScanOutcome(ScanKind.Walk, Completed: true, null));
            });
        var coordinator = new LaunchCoordinator(_store, _volumes.Object, _ => _scanner.Object, _clock.Object, queue);
        var plan = coordinator.PlanSession(Saved(UsbKey, ("NTFS-C0FFEE", @"C:\"), (DataKey, @"D:\"), (UsbKey, @"E:\Photos")), null);

        foreach (var tab in plan.UpdateOrder)
        {
            await coordinator.UpdateAsync(tab.View, tab.ScanRoot, CancellationToken.None, tab);
        }

        CollectionAssert.AreEqual(new[] { @"E:\Photos", @"C:\", @"D:\" }, ran);
        Assert.IsTrue(plan.Tabs.All(t => !t.View.IsStale));
    }
}
