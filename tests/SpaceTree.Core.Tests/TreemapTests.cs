using Microsoft.Extensions.Time.Testing;
using SpaceTree.Core.Treemap;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class TreemapTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong id, ulong parentId, string name) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, id);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size, ItemFlags flags = ItemFlags.None) =>
        new(id, parentId, name, size, size, Modified, flags, id);

    private static ItemTree Build(params ItemRecord[] records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    private static ItemTree Flat(params long[] sizes)
    {
        var records = new List<ItemRecord> { Folder(1, 0, @"C:\") };
        for (var i = 0; i < sizes.Length; i++)
        {
            records.Add(File((ulong)i + 2, 1, $"f{i}.bin", sizes[i]));
        }

        return Build(records.ToArray());
    }

    private static double Area(TreemapRect r) => r.Width * r.Height;

    private static IEnumerable<TreemapBox> ChildrenOf(TreemapResult result, Item folder) =>
        result.Boxes.Where(b => b.Item.Parent == folder);

    [TestMethod]
    public void given_papers_example_when_laid_out_then_each_area_is_proportional_to_its_size()
    {
        var tree = Flat(6, 6, 4, 3, 2, 2, 1);
        var bounds = new TreemapRect(0, 0, 8, 6); // inset by 1 leaves the paper's 6x4

        var result = TreemapLayout.Compute(tree.Root, bounds, minSide: 0);

        var children = ChildrenOf(result, tree.Root).ToList();
        Assert.HasCount(7, children);
        foreach (var box in children)
        {
            Assert.AreEqual(box.Item.SizeOnDisk, Area(box.Bounds), 1e-9, box.Item.Name);
        }
    }

    [TestMethod]
    public void given_three_level_tree_when_laid_out_then_children_fill_the_inset_area_of_their_parent()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "a"), File(3, 2, "x.bin", 500), File(4, 2, "y.bin", 300), File(5, 2, "z.bin", 100),
            Folder(6, 1, "b"), Folder(7, 6, "c"), File(8, 7, "w.bin", 700), File(9, 7, "v.bin", 200),
            File(10, 1, "top.bin", 1000));

        var result = TreemapLayout.Compute(tree.Root, new TreemapRect(0, 0, 400, 300), minSide: 0);

        var folders = result.Boxes.Where(b => b.Item.Children is { Count: > 0 }).ToList();
        Assert.HasCount(4, folders);
        foreach (var folder in folders)
        {
            var sum = ChildrenOf(result, folder.Item).Sum(c => Area(c.Bounds));
            Assert.AreEqual(Area(folder.Bounds.Inset(1)), sum, Area(folder.Bounds.Inset(1)) * 0.005, folder.Item.Name);
        }
    }

    [TestMethod]
    public void given_children_when_laid_out_then_every_child_lies_inside_its_parents_inset_and_comes_after_it()
    {
        var tree = Flat(10, 9, 8, 7, 6, 5, 4, 3, 2, 1);

        var result = TreemapLayout.Compute(tree.Root, new TreemapRect(0, 0, 200, 100), minSide: 0);

        Assert.AreEqual(tree.Root, result.Boxes[0].Item);
        var inner = result.Boxes[0].Bounds.Inset(1);
        foreach (var box in result.Boxes.Skip(1))
        {
            Assert.IsGreaterThanOrEqualTo(inner.X - 1e-9, box.Bounds.X);
            Assert.IsGreaterThanOrEqualTo(inner.Y - 1e-9, box.Bounds.Y);
            Assert.IsLessThanOrEqualTo(inner.X + inner.Width + 1e-9, box.Bounds.X + box.Bounds.Width);
            Assert.IsLessThanOrEqualTo(inner.Y + inner.Height + 1e-9, box.Bounds.Y + box.Bounds.Height);
            Assert.AreEqual(1, box.Depth);
        }
    }

    [TestMethod]
    public void given_small_items_when_laid_out_then_no_box_has_a_side_below_min_side()
    {
        var tree = Flat(1000, 500, 100, 10, 5, 1, 1, 1);

        var result = TreemapLayout.Compute(tree.Root, new TreemapRect(0, 0, 100, 60));

        Assert.IsLessThan(9, result.Boxes.Count);
        Assert.IsTrue(result.Boxes.All(b => b.Bounds.Width >= 3 && b.Bounds.Height >= 3));
    }

    [TestMethod]
    public void given_max_boxes_when_exceeded_then_layout_stops_and_is_truncated()
    {
        var tree = Flat(60, 50, 40, 30, 20, 10);

        var result = TreemapLayout.Compute(tree.Root, new TreemapRect(0, 0, 300, 200), maxBoxes: 4, minSide: 0);

        Assert.HasCount(4, result.Boxes);
        Assert.IsTrue(result.Truncated);
    }

    [TestMethod]
    public void given_exactly_max_boxes_when_laid_out_then_it_is_not_truncated()
    {
        var tree = Flat(60, 50, 40);

        var result = TreemapLayout.Compute(tree.Root, new TreemapRect(0, 0, 300, 200), maxBoxes: 4, minSide: 0);

        Assert.HasCount(4, result.Boxes);
        Assert.IsFalse(result.Truncated);
    }

    [TestMethod]
    public void given_size_zero_items_when_laid_out_then_they_are_skipped()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            File(2, 1, "a.bin", 100),
            File(3, 1, "empty.bin", 0),
            File(4, 1, "link.bin", 500, ItemFlags.Link),
            Folder(5, 1, "emptyFolder"));

        var result = TreemapLayout.Compute(tree.Root, new TreemapRect(0, 0, 200, 100), minSide: 0);

        CollectionAssert.AreEqual(new[] { @"C:\", "a.bin" }, result.Boxes.Select(b => b.Item.Name).ToArray());
    }

    [TestMethod]
    public void given_files_and_folders_when_laid_out_then_only_files_carry_a_file_type_key()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "d"), File(3, 2, "Movie.MP4", 100));

        var result = TreemapLayout.Compute(tree.Root, new TreemapRect(0, 0, 200, 100), minSide: 0);

        CollectionAssert.AreEqual(new string?[] { null, null, "mp4" }, result.Boxes.Select(b => b.FileTypeKey).ToArray());
    }

    [TestMethod]
    public void given_nested_boxes_when_hit_tested_then_the_deepest_box_wins()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "d"), File(3, 2, "a.bin", 100));
        var result = TreemapLayout.Compute(tree.Root, new TreemapRect(0, 0, 100, 100), minSide: 0);

        Assert.AreEqual("a.bin", TreemapHitTest.Find(result.Boxes, 50, 50)?.Item.Name);
        Assert.AreEqual(@"C:\", TreemapHitTest.Find(result.Boxes, 0.5, 0.5)?.Item.Name); // the root's own edge, outside d
        Assert.IsNull(TreemapHitTest.Find(result.Boxes, 150, 50));
    }

    [TestMethod]
    public void given_more_than_twelve_types_when_picking_top_types_then_the_twelve_biggest_win_and_the_rest_are_other()
    {
        var records = new List<ItemRecord> { Folder(1, 0, @"C:\") };
        for (var i = 0; i < 14; i++)
        {
            records.Add(File((ulong)i + 2, 1, $"f.t{i:D2}", 1000 - i * 10));
        }

        var tree = Build(records.ToArray());
        var top = TreemapPalette.TopTypes(tree.Root);

        Assert.HasCount(12, top);
        Assert.AreEqual("t00", top[0]);
        Assert.AreEqual("t11", top[11]);
        Assert.AreEqual(TreemapPalette.Colours[0], TreemapPalette.ColourOf("t00", top));
        Assert.AreEqual(TreemapPalette.Colours[11], TreemapPalette.ColourOf("t11", top));
        Assert.AreEqual(TreemapPalette.OtherColour, TreemapPalette.ColourOf("t12", top));
        Assert.AreEqual(TreemapPalette.OtherColour, TreemapPalette.ColourOf(null, top));
    }

    [TestMethod]
    public void given_palette_when_read_then_it_has_twelve_distinct_hex_colours()
    {
        Assert.HasCount(12, TreemapPalette.Colours);
        Assert.HasCount(12, TreemapPalette.Colours.Distinct());
        Assert.IsTrue(TreemapPalette.Colours.All(c => System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9A-F]{6}$")));
    }

    [TestMethod]
    public void given_a_tree_when_recomputed_then_legend_lists_top_types_with_sizes_and_other()
    {
        var records = new List<ItemRecord> { Folder(1, 0, @"C:\") };
        for (var i = 0; i < 13; i++)
        {
            records.Add(File((ulong)i + 2, 1, $"f.t{i:D2}", 2048 - i * 10));
        }

        using var vm = new TreemapViewModel(new TreeViewModel(Build(records.ToArray())), new FakeTimeProvider());

        vm.Recompute(new TreemapRect(0, 0, 400, 300));

        Assert.HasCount(13, vm.Legend);
        Assert.AreEqual(".t00", vm.Legend[0].Display);
        Assert.AreEqual(TreemapPalette.Colours[0], vm.Legend[0].ColourHex);
        Assert.AreEqual(SizeFormatter.Format(2048), vm.Legend[0].SizeText);
        Assert.AreEqual("Other", vm.Legend[12].Display);
        Assert.AreEqual(TreemapPalette.OtherColour, vm.Legend[12].ColourHex);
        Assert.IsNotEmpty(vm.Result.Boxes);
    }

    [TestMethod]
    public void given_a_box_when_asked_for_its_tooltip_then_path_size_and_share_of_the_scan_root()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "d"), File(3, 2, "a.bin", 1024), File(4, 1, "b.bin", 3072));
        using var vm = new TreemapViewModel(new TreeViewModel(tree), new FakeTimeProvider());
        vm.Recompute(new TreemapRect(0, 0, 400, 300));
        var box = vm.Result.Boxes.Single(b => b.Item.Name == "a.bin");

        var text = vm.TooltipFor(box);

        Assert.AreEqual($"C:\\d\\a.bin\nSize on Disk: {SizeFormatter.Format(1024)} ({(25.0).ToString("F1", System.Globalization.CultureInfo.CurrentCulture)}% of Scan Root)", text);
    }

    [TestMethod]
    public void given_inactive_view_model_when_resized_then_nothing_is_computed_until_it_becomes_active()
    {
        using var vm = new TreemapViewModel(new TreeViewModel(Flat(10, 20)), new FakeTimeProvider());

        vm.Resize(new TreemapRect(0, 0, 300, 200));
        Assert.IsEmpty(vm.Result.Boxes);

        vm.IsActive = true;
        Assert.IsNotEmpty(vm.Result.Boxes);
    }
}
