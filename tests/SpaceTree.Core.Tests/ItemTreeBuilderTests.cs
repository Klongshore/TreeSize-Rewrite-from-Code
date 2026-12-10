namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class ItemTreeBuilderTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong id, ulong parentId, string name) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name, long sizeOnDisk, long logicalSize = -1) =>
        new(id, parentId, name, sizeOnDisk, logicalSize < 0 ? sizeOnDisk : logicalSize, Modified, ItemFlags.None, 0);

    private static ItemTree Build(IEnumerable<ItemRecord> records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    /// <summary>Depth-first listing of every Item in display order, with its sizes.</summary>
    private static List<string> Describe(ItemTree tree)
    {
        var lines = new List<string>();
        var stack = new Stack<Item>();
        stack.Push(tree.Root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            lines.Add($"{item.FullPath}|{item.SizeOnDisk}|{item.LogicalSize}|{item.Flags}");
            if (item.Children is { } children)
            {
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }

        return lines;
    }

    private static readonly ItemRecord[] SampleInOrder =
    [
        Folder(1, 0, @"C:\"),
        Folder(2, 1, "Users"),
        Folder(3, 2, "Ann"),
        File(4, 3, "video.mp4", 5000),
        File(5, 3, "notes.txt", 10),
        Folder(6, 1, "Windows"),
        File(7, 6, "system.dll", 3000),
        File(8, 1, "pagefile.sys", 4000),
    ];

    [TestMethod]
    public void given_records_out_of_order_when_built_then_tree_matches_in_order_build()
    {
        var inOrder = Describe(Build(SampleInOrder));

        var reversed = Describe(Build(SampleInOrder.Reverse()));
        var shuffled = Describe(Build(SampleInOrder.OrderBy(r => r.Name.Length).ThenBy(r => r.Id % 3)));

        CollectionAssert.AreEqual(inOrder, reversed);
        CollectionAssert.AreEqual(inOrder, shuffled);
    }

    [TestMethod]
    public void given_child_before_parent_when_built_then_child_is_attached_to_parent()
    {
        var tree = Build([File(3, 2, "a.txt", 10), Folder(2, 1, "Docs"), Folder(1, 0, @"D:\")]);

        Assert.AreEqual(@"D:\Docs\a.txt", tree.Root.Children![0].Children![0].FullPath);
    }

    [TestMethod]
    public void given_folder_with_two_files_when_built_then_folder_size_is_their_sum()
    {
        var tree = Build([Folder(1, 0, @"C:\"), File(2, 1, "a.bin", 4096, 4000), File(3, 1, "b.bin", 8192, 8000)]);

        Assert.AreEqual(12288L, tree.Root.SizeOnDisk);
        Assert.AreEqual(12000L, tree.Root.LogicalSize);
    }

    [TestMethod]
    public void given_nested_folders_when_built_then_each_total_covers_everything_below()
    {
        var tree = Build(SampleInOrder);

        var users = tree.Root.Children!.Single(i => i.Name == "Users");
        Assert.AreEqual(5010L, users.SizeOnDisk);
        Assert.AreEqual(12010L, tree.Root.SizeOnDisk);
        Assert.AreEqual(12010L, tree.Root.LogicalSize);
    }

    [TestMethod]
    public void given_folder_when_built_then_own_sizes_stay_zero_and_totals_hold_the_sum()
    {
        var tree = Build([Folder(1, 0, @"C:\"), File(2, 1, "a.bin", 100)]);

        Assert.AreEqual(0L, tree.Root.OwnSizeOnDisk);
        Assert.AreEqual(0L, tree.Root.OwnLogicalSize);
        Assert.AreEqual(100L, tree.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_compressed_file_when_built_then_size_on_disk_and_logical_size_are_kept_apart()
    {
        var tree = Build([Folder(1, 0, @"C:\"), File(2, 1, "big.log", 1000, 50_000)]);

        var file = tree.Root.Children![0];
        Assert.AreEqual(1000L, file.SizeOnDisk);
        Assert.AreEqual(50_000L, file.LogicalSize);
    }

    [TestMethod]
    public void given_large_file_and_small_folder_when_sorted_then_file_comes_first()
    {
        var tree = Build([Folder(1, 0, @"C:\"), Folder(2, 1, "Small"), File(3, 2, "x", 10), File(4, 1, "huge.iso", 999)]);

        CollectionAssert.AreEqual(new[] { "huge.iso", "Small" }, tree.Root.Children!.Select(i => i.Name).ToArray());
    }

    [TestMethod]
    public void given_children_of_different_sizes_when_sorted_then_largest_first_at_every_level()
    {
        var tree = Build(SampleInOrder);

        CollectionAssert.AreEqual(new[] { "Users", "pagefile.sys", "Windows" }, tree.Root.Children!.Select(i => i.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "video.mp4", "notes.txt" }, tree.Root.Children![0].Children![0].Children!.Select(i => i.Name).ToArray());
    }

    [TestMethod]
    public void given_equal_sizes_when_sorted_then_by_name_ignoring_case()
    {
        var tree = Build([Folder(1, 0, @"C:\"), File(2, 1, "charlie", 5), File(3, 1, "Bravo", 5), File(4, 1, "alpha", 5)]);

        CollectionAssert.AreEqual(new[] { "alpha", "Bravo", "charlie" }, tree.Root.Children!.Select(i => i.Name).ToArray());
    }

    [TestMethod]
    public void given_file_when_built_then_it_has_no_children_and_empty_folder_has_empty_children()
    {
        var tree = Build([Folder(1, 0, @"C:\"), File(2, 1, "a", 5), Folder(3, 1, "Empty")]);

        Assert.IsNull(tree.Root.Children!.Single(i => i.Name == "a").Children);
        Assert.IsEmpty(tree.Root.Children!.Single(i => i.Name == "Empty").Children!);
    }

    [TestMethod]
    public void given_record_when_built_then_item_keeps_its_details_and_parent()
    {
        var record = new ItemRecord(2, 1, "a.txt", 4096, 12, Modified, ItemFlags.Compressed | ItemFlags.CloudOnly, 0x0001_0000_0000_002A);

        var tree = Build([Folder(1, 0, @"D:\Photos"), record]);

        var item = tree.Root.Children![0];
        Assert.AreSame(tree.Root, item.Parent);
        Assert.IsNull(tree.Root.Parent);
        Assert.AreEqual(@"D:\Photos\a.txt", item.FullPath);
        Assert.AreEqual(@"D:\Photos", tree.Root.FullPath);
        Assert.AreEqual(Modified, item.LastModifiedUtc);
        Assert.AreEqual(ItemFlags.Compressed | ItemFlags.CloudOnly, item.Flags);
        Assert.AreEqual(0x0001_0000_0000_002AUL, item.FileId);
    }

    [TestMethod]
    public void given_deeply_nested_item_when_full_path_read_then_it_is_built_from_every_parent()
    {
        var records = new List<ItemRecord> { Folder(1, 0, @"C:\") };
        for (ulong id = 2; id <= 200; id++)
        {
            records.Add(Folder(id, id - 1, "d"));
        }

        var tree = Build(records);
        var deepest = tree.Root;
        while (deepest.Children is [var only, ..])
        {
            deepest = only;
        }

        Assert.AreEqual(@"C:\" + string.Join('\\', Enumerable.Repeat("d", 199)), deepest.FullPath);
    }

    [TestMethod]
    public void given_no_scan_root_when_built_then_throws()
    {
        var builder = new ItemTreeBuilder();
        builder.Add(File(2, 1, "a", 5));

        Assert.ThrowsExactly<InvalidOperationException>(() => builder.Build());
    }
}
