using Microsoft.Extensions.Time.Testing;
using SpaceTree.Core.Treemap;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class TreemapInteractionTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly TreemapRect Bounds = new(0, 0, 400, 300);

    private static ItemRecord Folder(ulong id, ulong parentId, string name) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, id);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size) =>
        new(id, parentId, name, size, size, Modified, ItemFlags.None, id);

    /// <summary>C:\ with a\ (b\ (deep.mp4, big.mp4), x.txt), c.bin and tiny.dat (too small to be drawn).</summary>
    private static ItemTree SampleTree()
    {
        var builder = new ItemTreeBuilder();
        builder.Add(Folder(1, 0, @"C:\"));
        builder.Add(Folder(2, 1, "a"));
        builder.Add(Folder(3, 2, "b"));
        builder.Add(File(4, 3, "deep.mp4", 4_000_000));
        builder.Add(File(5, 3, "big.mp4", 3_000_000));
        builder.Add(File(6, 2, "x.txt", 1_000_000));
        builder.Add(File(7, 1, "c.bin", 2_000_000));
        builder.Add(File(8, 1, "tiny.dat", 1));
        return builder.Build();
    }

    private static Item Find(ItemTree tree, params string[] names)
    {
        var item = tree.Root;
        foreach (var name in names)
        {
            item = item.Children!.Single(c => c.Name == name);
        }

        return item;
    }

    private static (TreeViewModel Tree, TreemapViewModel Map) Create(ItemTree? tree = null)
    {
        var view = new TreeViewModel(tree ?? SampleTree());
        var map = new TreemapViewModel(view, new FakeTimeProvider());
        map.Recompute(Bounds);
        return (view, map);
    }

    [TestMethod]
    public void given_a_folder_when_zoomed_in_then_it_is_the_zoom_root_and_the_breadcrumb_runs_from_the_scan_root()
    {
        var (view, map) = Create();
        using var _ = map;
        var b = Find(view.Tree!, "a", "b");

        map.ZoomIn(b);

        Assert.AreSame(b, map.ZoomRoot);
        CollectionAssert.AreEqual(new[] { view.Tree!.Root, b.Parent!, b }, map.Breadcrumb.ToArray());
        Assert.AreSame(b, map.Result.Boxes[0].Item);
    }

    [TestMethod]
    public void given_a_file_when_zoomed_in_then_its_parent_folder_is_the_zoom_root()
    {
        var (view, map) = Create();
        using var _ = map;

        map.ZoomIn(Find(view.Tree!, "a", "b", "deep.mp4"));

        Assert.AreSame(Find(view.Tree!, "a", "b"), map.ZoomRoot);
    }

    [TestMethod]
    public void given_a_zoom_when_zoomed_to_a_crumb_then_the_breadcrumb_is_cut_there_and_the_scan_root_clears_the_zoom()
    {
        var (view, map) = Create();
        using var _ = map;
        var a = Find(view.Tree!, "a");
        map.ZoomIn(Find(view.Tree!, "a", "b"));

        map.ZoomTo(a);
        CollectionAssert.AreEqual(new[] { view.Tree!.Root, a }, map.Breadcrumb.ToArray());

        map.ZoomTo(view.Tree!.Root);
        Assert.IsNull(map.ZoomRoot);
        CollectionAssert.AreEqual(new[] { view.Tree!.Root }, map.Breadcrumb.ToArray());
    }

    [TestMethod]
    public void given_a_zoom_when_laid_out_then_the_legend_counts_only_the_types_below_the_zoom_root()
    {
        var (view, map) = Create();
        using var _ = map;

        map.ZoomIn(Find(view.Tree!, "a", "b"));

        CollectionAssert.AreEqual(new[] { "mp4" }, map.TopTypes.ToArray());
    }

    [TestMethod]
    public void given_the_zoom_root_is_removed_when_the_tree_changes_then_the_zoom_goes_to_the_deepest_surviving_ancestor()
    {
        var (view, map) = Create();
        using var _ = map;
        map.ZoomIn(Find(view.Tree!, "a", "b"));

        view.RemoveItems([Find(view.Tree!, "a", "b")]);
        map.Recompute();

        Assert.AreSame(Find(view.Tree!, "a"), map.ZoomRoot);
        Assert.AreEqual(2, map.Breadcrumb.Count);
    }

    [TestMethod]
    public void given_an_ancestor_of_the_zoom_root_is_removed_when_the_tree_changes_then_the_zoom_goes_to_the_scan_root()
    {
        var (view, map) = Create();
        using var _ = map;
        map.ZoomIn(Find(view.Tree!, "a", "b"));

        view.RemoveItems([Find(view.Tree!, "a")]);
        map.Recompute();

        Assert.IsNull(map.ZoomRoot);
        Assert.AreSame(view.Tree!.Root, map.Result.Boxes[0].Item);
    }

    [TestMethod]
    public void given_the_zoom_root_is_replaced_by_a_new_item_when_the_tree_changes_then_the_zoom_follows_it_by_path()
    {
        var (view, map) = Create();
        using var _ = map;
        map.ZoomIn(Find(view.Tree!, "a", "b"));

        view.ReplaceTree(SampleTree());
        map.Recompute();

        Assert.AreSame(Find(view.Tree!, "a", "b"), map.ZoomRoot);
    }

    [TestMethod]
    public void given_a_selected_row_when_a_box_exists_then_selected_box_is_that_box()
    {
        var (view, map) = Create();
        using var _ = map;
        var file = Find(view.Tree!, "a", "b", "deep.mp4");

        view.Reveal(file);

        Assert.AreSame(file, map.SelectedBox!.Item);
    }

    [TestMethod]
    public void given_a_selected_item_without_a_box_when_looked_up_then_selected_box_is_its_nearest_drawn_ancestor()
    {
        var (view, map) = Create();
        using var _ = map;
        var tiny = Find(view.Tree!, "tiny.dat");
        Assert.IsFalse(map.Result.Boxes.Any(b => b.Item == tiny));

        view.Reveal(tiny);

        Assert.AreSame(view.Tree!.Root, map.SelectedBox!.Item);
    }

    [TestMethod]
    public void given_a_selection_outside_the_zoom_root_when_looked_up_then_there_is_no_selected_box()
    {
        var (view, map) = Create();
        using var _ = map;
        map.ZoomIn(Find(view.Tree!, "a", "b"));

        view.Reveal(Find(view.Tree!, "c.bin"));

        Assert.IsNull(map.SelectedBox);
    }

    [TestMethod]
    public void given_no_selection_when_looked_up_then_there_is_no_selected_box()
    {
        var (_, map) = Create();
        using var _ = map;

        Assert.IsNull(map.SelectedBox);
    }

    [TestMethod]
    public void given_the_tree_selection_changes_when_observed_then_selected_box_is_announced()
    {
        var (view, map) = Create();
        using var _ = map;
        var raised = new List<string?>();
        map.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        view.Reveal(Find(view.Tree!, "c.bin"));

        CollectionAssert.Contains(raised, nameof(TreemapViewModel.SelectedBox));
    }

    [TestMethod]
    public void given_a_box_when_selected_then_the_item_is_revealed_in_the_tree()
    {
        var (view, map) = Create();
        using var _ = map;
        var box = map.Result.Boxes.Single(b => b.Item.Name == "deep.mp4");

        map.Select(box);

        Assert.AreSame(box.Item, view.SelectedRow!.Item);
        Assert.IsTrue(view.Rows.Any(r => r.Item == box.Item));
    }

    [TestMethod]
    public void given_a_right_clicked_box_when_the_menu_reads_the_selection_then_it_is_that_boxes_item()
    {
        var (_, map) = Create();
        using var _ = map;
        IItemSelection selection = map;
        Assert.IsEmpty(selection.SelectedItems);

        var box = map.Result.Boxes.Single(b => b.Item.Name == "c.bin");
        map.RightClickedBox = box;

        CollectionAssert.AreEqual(new[] { box.Item }, selection.SelectedItems.ToArray());
    }

    [TestMethod]
    public void given_a_legend_colour_when_clicked_then_the_tree_is_filtered_to_that_type_and_the_filter_is_announced()
    {
        var (view, map) = Create();
        using var _ = map;
        string? applied = null;
        map.FilterApplied += (_, pattern) => applied = pattern;

        map.LegendClick("mp4");

        Assert.AreEqual("*.mp4", applied);
        Assert.IsTrue(view.IsFiltered);
        Assert.AreEqual("*.mp4", view.FilterPattern);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    public void given_other_or_an_empty_key_when_the_legend_is_clicked_then_nothing_happens(string? key)
    {
        var (view, map) = Create();
        using var _ = map;
        var raised = false;
        map.FilterApplied += (_, _) => raised = true;

        map.LegendClick(key);

        Assert.IsFalse(raised);
        Assert.IsFalse(view.IsFiltered);
    }
}
