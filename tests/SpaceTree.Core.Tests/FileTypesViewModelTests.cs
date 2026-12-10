using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class FileTypesViewModelTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private FakeTimeProvider _time = null!;

    [TestInitialize]
    public void SetUp() => _time = new FakeTimeProvider();

    private static ItemRecord Folder(ulong id, ulong parentId, string name, ItemFlags extra = ItemFlags.None) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder | extra, id);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size, ItemFlags flags = ItemFlags.None, ulong? fileId = null) =>
        new(id, parentId, name, size, size + 5, Modified, flags, fileId ?? id);

    private static ItemTree Build(params ItemRecord[] records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    private FileTypesViewModel Create(TreeViewModel tree) => new(tree, _time);

    private static ItemTree Sample() => Build(
        Folder(1, 0, @"C:\"),
        Folder(2, 1, "a"),
        File(3, 2, "x.MP4", 600),
        File(4, 2, "y.mp4", 200),
        File(5, 1, "z.txt", 100),
        File(6, 1, "README", 100));

    [TestMethod]
    public void given_files_of_several_types_when_recomputed_then_totals_per_type_largest_first()
    {
        var vm = Create(new TreeViewModel(Sample()));

        vm.Recompute();

        CollectionAssert.AreEqual(new[] { "mp4", "", "txt" }, vm.Rows.Select(r => r.Key).ToArray());
        Assert.AreEqual(2, vm.Rows[0].Files);
        Assert.AreEqual(800, vm.Rows[0].SizeOnDisk);
        Assert.AreEqual(".mp4", vm.Rows[0].DisplayName);
        Assert.AreEqual("(no extension)", vm.Rows[1].DisplayName);
        Assert.AreEqual(SizeFormatter.Format(800), vm.Rows[0].SizeOnDiskText);
    }

    [TestMethod]
    public void given_equal_sizes_when_recomputed_then_ties_sort_by_key()
    {
        var tree = Build(Folder(1, 0, @"C:\"), File(2, 1, "a.zip", 10), File(3, 1, "b.avi", 10), File(4, 1, "c.mp3", 10));
        var vm = Create(new TreeViewModel(tree));

        vm.Recompute();

        CollectionAssert.AreEqual(new[] { "avi", "mp3", "zip" }, vm.Rows.Select(r => r.Key).ToArray());
    }

    [TestMethod]
    public void given_links_and_hard_link_copies_when_recomputed_then_they_are_not_counted()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            File(2, 1, "a.dat", 100, fileId: 50),
            File(3, 1, "b.dat", 100, fileId: 50),
            File(4, 1, "l.dat", 900, ItemFlags.Link));
        var vm = Create(new TreeViewModel(tree));

        vm.Recompute();

        Assert.AreEqual(1, vm.Rows.Count);
        Assert.AreEqual(1, vm.Rows[0].Files);
        Assert.AreEqual(100, vm.Rows[0].SizeOnDisk);
    }

    [TestMethod]
    public void given_files_when_recomputed_then_percent_is_of_the_scan_root_size_on_disk()
    {
        var vm = Create(new TreeViewModel(Sample()));

        vm.Recompute();

        Assert.AreEqual(80.0, vm.Rows[0].PercentOfScanRoot, 0.0001);
        Assert.AreEqual(10.0, vm.Rows[1].PercentOfScanRoot, 0.0001);
        Assert.AreEqual(80.0.ToString("F1", CultureInfo.CurrentCulture), vm.Rows[0].PercentText);
    }

    [TestMethod]
    public void given_an_empty_root_when_recomputed_then_there_are_no_rows()
    {
        var vm = Create(new TreeViewModel(Build(Folder(1, 0, @"C:\"))));

        vm.Recompute();

        Assert.AreEqual(0, vm.Rows.Count);
    }

    [TestMethod]
    public void given_an_unreadable_folder_when_recomputed_then_the_lower_bound_note_shows()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "locked", ItemFlags.Unreadable), File(3, 1, "a.txt", 10));
        var vm = Create(new TreeViewModel(tree));

        vm.Recompute();

        Assert.IsNotNull(vm.LowerBoundNote);
    }

    [TestMethod]
    public void given_all_readable_when_recomputed_then_there_is_no_note()
    {
        var vm = Create(new TreeViewModel(Sample()));

        vm.Recompute();

        Assert.IsNull(vm.LowerBoundNote);
    }

    [TestMethod]
    public void given_a_row_with_extension_when_applied_then_the_tree_is_filtered_and_the_event_raised()
    {
        var tree = new TreeViewModel(Sample());
        var vm = Create(tree);
        vm.Recompute();
        var raised = new List<string>();
        vm.FilterApplied += (_, pattern) => raised.Add(pattern);

        vm.ApplyFilterCommand.Execute(vm.Rows[0]);

        Assert.AreEqual("*.mp4", tree.FilterPattern);
        CollectionAssert.AreEqual(new[] { "*.mp4" }, raised);
    }

    [TestMethod]
    public void given_the_no_extension_row_when_applying_then_the_command_is_disabled()
    {
        var tree = new TreeViewModel(Sample());
        var vm = Create(tree);
        vm.Recompute();
        var none = vm.Rows.Single(r => r.Key == "");
        var raised = 0;
        vm.FilterApplied += (_, _) => raised++;

        Assert.IsFalse(vm.ApplyFilterCommand.CanExecute(none));
        vm.ApplyFilterCommand.Execute(none);

        Assert.IsFalse(tree.IsFiltered);
        Assert.AreEqual(0, raised);
    }

    [TestMethod]
    public void given_inactive_when_tree_changes_then_it_only_becomes_dirty_and_activating_recomputes()
    {
        var tree = new TreeViewModel(Sample());
        var vm = Create(tree);
        vm.IsActive = true;
        vm.IsActive = false;
        var before = vm.Rows.Select(r => r.Files).ToArray();

        tree.RemoveItems([tree.Tree!.Root.Children![0].Children![0]]);

        Assert.IsTrue(vm.IsDirty);
        CollectionAssert.AreEqual(before, vm.Rows.Select(r => r.Files).ToArray());
        vm.IsActive = true;
        Assert.IsFalse(vm.IsDirty);
        CollectionAssert.AreNotEqual(before, vm.Rows.Select(r => r.Files).ToArray());
    }

    [TestMethod]
    public void given_active_when_tree_changes_then_it_recomputes_and_throttles_to_once_a_second()
    {
        var tree = new TreeViewModel(Sample());
        var vm = Create(tree);
        vm.IsActive = true;
        var changes = 0;
        vm.Rows.CollectionChanged += (_, e) => changes += e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset ? 1 : 0;

        var files = tree.Tree!.Root.Children![0].Children!.ToList();
        tree.RemoveItems([files[0]]);
        tree.RemoveItems([files[1]]);

        Assert.AreEqual(1, changes);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.AreEqual(2, changes);
    }
}

