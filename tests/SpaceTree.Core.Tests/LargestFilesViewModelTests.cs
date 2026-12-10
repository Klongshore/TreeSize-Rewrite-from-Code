using Microsoft.Extensions.Time.Testing;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class LargestFilesViewModelTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private FakeTimeProvider _time = null!;
    private List<int> _saved = null!;

    [TestInitialize]
    public void SetUp()
    {
        _time = new FakeTimeProvider();
        _saved = [];
    }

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

    private LargestFilesViewModel Create(TreeViewModel tree, int count = 100) =>
        new(tree, _time, count, _saved.Add);

    private static string[] Names(LargestFilesViewModel vm) => vm.Rows.Select(r => r.Name).ToArray();

    private static ItemTree Sample() => Build(
        Folder(1, 0, @"C:\"),
        Folder(2, 1, "a"),
        Folder(3, 1, "b"),
        File(4, 2, "small.txt", 10),
        File(5, 2, "big.bin", 1000),
        File(6, 3, "mid.dat", 500),
        File(7, 3, "huge.iso", 5000));

    [TestMethod]
    public void given_files_in_several_folders_when_recomputed_then_biggest_first_with_rank_and_folder()
    {
        var vm = Create(new TreeViewModel(Sample()));

        vm.Recompute();

        CollectionAssert.AreEqual(new[] { "huge.iso", "big.bin", "mid.dat", "small.txt" }, Names(vm));
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, vm.Rows.Select(r => r.Rank).ToArray());
        Assert.AreEqual(@"C:\b", vm.Rows[0].Folder);
        Assert.AreEqual(SizeFormatter.Format(5000), vm.Rows[0].SizeOnDiskText);
        Assert.AreEqual(SizeFormatter.Format(5005), vm.Rows[0].LogicalSizeText);
    }

    [TestMethod]
    public void given_equal_sizes_when_recomputed_then_ties_sort_by_path_ignoring_case()
    {
        var tree = Build(Folder(1, 0, @"C:\"), File(2, 1, "b.txt", 10), File(3, 1, "A.txt", 10), File(4, 1, "c.txt", 10));
        var vm = Create(new TreeViewModel(tree));

        vm.Recompute();

        CollectionAssert.AreEqual(new[] { "A.txt", "b.txt", "c.txt" }, Names(vm));
    }

    [TestMethod]
    public void given_more_equal_files_than_count_when_recomputed_then_the_paths_sorting_first_are_kept()
    {
        var tree = Build(Folder(1, 0, @"C:\"), File(2, 1, "d.txt", 10), File(3, 1, "a.txt", 10), File(4, 1, "c.txt", 10), File(5, 1, "b.txt", 10), File(6, 1, "z.txt", 99));
        var vm = Create(new TreeViewModel(tree), count: 3);

        vm.Recompute();

        CollectionAssert.AreEqual(new[] { "z.txt", "a.txt", "b.txt" }, Names(vm));
    }

    [TestMethod]
    public void given_folders_links_and_hard_link_copies_when_recomputed_then_only_counted_files_are_listed()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "big folder"),
            File(3, 2, "inside.txt", 100),
            File(4, 1, "link", 0, ItemFlags.Link),
            File(5, 1, "first.bin", 700, fileId: 77),
            File(6, 1, "second.bin", 700, fileId: 77));
        var vm = Create(new TreeViewModel(tree));

        vm.Recompute();

        CollectionAssert.AreEqual(new[] { "first.bin", "inside.txt" }, Names(vm));
    }

    [TestMethod]
    public void given_count_changed_when_set_then_it_is_saved_and_the_list_recomputed()
    {
        var vm = Create(new TreeViewModel(Sample()), count: 100);
        vm.IsActive = true;

        vm.Count = 2;

        CollectionAssert.AreEqual(new[] { 2 }, _saved);
        CollectionAssert.AreEqual(new[] { "huge.iso", "big.bin" }, Names(vm));
    }

    [TestMethod]
    public void given_inactive_when_count_changes_then_it_is_saved_and_recomputed_on_activation()
    {
        var vm = Create(new TreeViewModel(Sample()), count: 100);

        vm.Count = 2;

        CollectionAssert.AreEqual(new[] { 2 }, _saved);
        Assert.AreEqual(0, vm.Rows.Count);
        vm.IsActive = true;
        Assert.AreEqual(2, vm.Rows.Count);
    }

    [TestMethod]
    public void given_the_list_clears_the_selection_when_rows_are_replaced_then_surviving_rows_are_selected_again()
    {
        var vm = Create(new TreeViewModel(Sample()));
        vm.Recompute();
        vm.SelectedRows.Add(vm.Rows[1]);
        var item = vm.Rows[1].Item;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LargestFilesViewModel.Rows))
            {
                vm.SelectedRows.Clear();
            }
        };

        vm.Recompute();

        Assert.AreSame(item, vm.SelectedItems.Single());
    }

    [TestMethod]
    public void given_disposed_when_tree_changes_then_nothing_recomputes()
    {
        var tree = new TreeViewModel(Sample());
        var vm = Create(tree);
        vm.IsActive = true;
        var rows = vm.Rows;
        vm.Dispose();

        tree.RemoveItems([tree.Tree!.Root.Children![0].Children![0]]);
        _time.Advance(TimeSpan.FromSeconds(2));

        Assert.AreSame(rows, vm.Rows);
    }

    [TestMethod]
    public void given_same_count_when_set_then_nothing_is_saved()
    {
        var vm = Create(new TreeViewModel(Sample()), count: 500);

        vm.Count = 500;

        Assert.AreEqual(0, _saved.Count);
    }

    [TestMethod]
    public void given_inactive_when_tree_changes_then_it_only_becomes_dirty_and_activating_recomputes_at_once()
    {
        var tree = new TreeViewModel(Sample());
        var vm = Create(tree);
        vm.IsActive = true;
        vm.IsActive = false;
        var before = vm.Rows;

        tree.RemoveItems([tree.Tree!.Root.Children![0].Children![0]]);

        Assert.IsTrue(vm.IsDirty);
        Assert.AreSame(before, vm.Rows);
        vm.IsActive = true;
        Assert.IsFalse(vm.IsDirty);
        Assert.AreNotSame(before, vm.Rows);
    }

    [TestMethod]
    public void given_active_when_tree_changes_repeatedly_then_it_recomputes_at_most_once_a_second()
    {
        var tree = new TreeViewModel(Sample());
        var vm = Create(tree);
        vm.IsActive = true;
        var first = vm.Rows;
        var changes = 0;
        vm.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(LargestFilesViewModel.Rows) ? 1 : 0;

        // Each removal raises TreeChanged: the first recomputes at once, the others wait for the interval.
        var files = tree.Tree!.Root.Children!.SelectMany(f => f.Children!).ToList();
        tree.RemoveItems([files[0]]);
        tree.RemoveItems([files[1]]);
        tree.RemoveItems([files[2]]);

        Assert.AreEqual(1, changes);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.AreEqual(2, changes);
        Assert.AreNotSame(first, vm.Rows);
        Assert.AreEqual(1, vm.Rows.Count);
    }

    [TestMethod]
    public void given_a_scan_root_that_is_a_lower_bound_when_recomputed_then_a_note_is_shown()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "locked", ItemFlags.Unreadable), File(3, 1, "a.txt", 5));
        var vm = Create(new TreeViewModel(tree));

        vm.Recompute();

        Assert.IsNotNull(vm.LowerBoundNote);
    }

    [TestMethod]
    public void given_a_readable_tree_when_recomputed_then_there_is_no_note()
    {
        var vm = Create(new TreeViewModel(Sample()));

        vm.Recompute();

        Assert.IsNull(vm.LowerBoundNote);
    }

    [TestMethod]
    public void given_no_tree_yet_when_recomputed_then_rows_are_empty()
    {
        var vm = Create(new TreeViewModel());

        vm.Recompute();

        Assert.AreEqual(0, vm.Rows.Count);
        Assert.IsNull(vm.LowerBoundNote);
    }

    [TestMethod]
    public void given_a_file_recycled_from_the_list_when_removed_from_the_tree_then_it_leaves_the_list()
    {
        var tree = new TreeViewModel(Sample());
        var vm = Create(tree);
        vm.IsActive = true;
        var huge = vm.Rows[0].Item;

        tree.RemoveItems([huge]);

        Assert.IsFalse(Names(vm).Contains("huge.iso"));
    }

    [TestMethod]
    public void given_selected_rows_when_asked_then_items_come_in_display_order()
    {
        var vm = Create(new TreeViewModel(Sample()));
        vm.Recompute();
        vm.SelectedRows.Add(vm.Rows[2]);
        vm.SelectedRows.Add(vm.Rows[0]);

        CollectionAssert.AreEqual(new[] { vm.Rows[0].Item, vm.Rows[2].Item }, vm.SelectedItems.ToArray());
    }

    [TestMethod]
    public void given_a_selection_when_recomputed_then_rows_of_surviving_items_stay_selected()
    {
        var tree = new TreeViewModel(Sample());
        var vm = Create(tree);
        vm.Recompute();
        vm.SelectedRows.Add(vm.Rows[1]);
        var item = vm.Rows[1].Item;

        vm.Recompute();

        Assert.AreEqual(1, vm.SelectedRows.Count);
        Assert.AreSame(item, vm.SelectedItems[0]);
        Assert.IsTrue(vm.Rows.Contains(vm.SelectedRows[0]));
    }
}
