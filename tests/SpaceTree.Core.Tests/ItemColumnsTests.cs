namespace SpaceTree.Core.Tests;

/// <summary>The column values every Item carries besides its sizes: counts, newest date and % of parent.</summary>
[TestClass]
public sealed class ItemColumnsTests
{
    private static readonly DateTime Old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Newer = new(2024, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Newest = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong id, ulong parentId, string name, DateTime? modified = null, ItemFlags extra = ItemFlags.None) =>
        new(id, parentId, name, 0, 0, modified ?? Old, ItemFlags.Folder | extra, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size, DateTime? modified = null, ulong fileId = 0) =>
        new(id, parentId, name, size, size, modified ?? Old, ItemFlags.None, fileId);

    private static ItemTree Build(params ItemRecord[] records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    private static Item Find(ItemTree tree, string relativePath)
    {
        var item = tree.Root;
        foreach (var name in relativePath.Split('\\'))
        {
            item = item.Children!.Single(c => c.Name == name);
        }

        return item;
    }

    /// <summary>
    /// C:\
    ///   Users
    ///     Ann
    ///       Docs
    ///         a.txt
    ///       b.txt
    ///     Empty
    ///   c.txt
    /// </summary>
    private static readonly ItemRecord[] Nested =
    [
        Folder(1, 0, @"C:\"),
        Folder(2, 1, "Users"),
        Folder(3, 2, "Ann"),
        Folder(4, 3, "Docs"),
        File(5, 4, "a.txt", 100, Newer),
        File(6, 3, "b.txt", 200),
        Folder(7, 2, "Empty", Newest),
        File(8, 1, "c.txt", 300),
    ];

    [TestMethod]
    public void given_nested_folders_when_built_then_files_and_folders_count_everything_below_but_not_the_folder_itself()
    {
        var tree = Build(Nested);

        Assert.AreEqual("3|4", $"{tree.Root.Files}|{tree.Root.Folders}");
        Assert.AreEqual("2|3", $"{Find(tree, "Users").Files}|{Find(tree, "Users").Folders}");
        Assert.AreEqual("2|1", $"{Find(tree, @"Users\Ann").Files}|{Find(tree, @"Users\Ann").Folders}");
        Assert.AreEqual("1|0", $"{Find(tree, @"Users\Ann\Docs").Files}|{Find(tree, @"Users\Ann\Docs").Folders}");
        Assert.AreEqual("0|0", $"{Find(tree, @"Users\Empty").Files}|{Find(tree, @"Users\Empty").Folders}");
        Assert.AreEqual("0|0", $"{Find(tree, "c.txt").Files}|{Find(tree, "c.txt").Folders}");
    }

    [TestMethod]
    public void given_link_and_unreadable_folders_when_built_then_they_count_as_folders_with_nothing_below()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "Junction", extra: ItemFlags.Link),
            Folder(3, 1, "Locked", extra: ItemFlags.Unreadable),
            new ItemRecord(4, 1, "shortcut", 0, 0, Old, ItemFlags.Link, 0));

        Assert.AreEqual("1|2", $"{tree.Root.Files}|{tree.Root.Folders}");
    }

    [TestMethod]
    public void given_hard_links_when_built_then_every_link_counts_as_a_file()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            File(2, 1, "a.bin", 4096, fileId: 7),
            File(3, 1, "b.bin", 4096, fileId: 7));

        Assert.AreEqual(2, tree.Root.Files);
        Assert.AreEqual(4096, tree.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_nested_folders_when_built_then_a_folder_last_modified_is_the_newest_date_of_anything_inside_it()
    {
        var tree = Build(Nested);

        Assert.AreEqual(Newest, tree.Root.LastModifiedUtc);
        Assert.AreEqual(Newest, Find(tree, "Users").LastModifiedUtc);
        Assert.AreEqual(Newer, Find(tree, @"Users\Ann").LastModifiedUtc);
        Assert.AreEqual(Newer, Find(tree, @"Users\Ann\Docs").LastModifiedUtc);
        Assert.AreEqual(Old, Find(tree, @"Users\Ann\Docs").OwnLastModifiedUtc);
        Assert.AreEqual(Old, Find(tree, "c.txt").LastModifiedUtc);
    }

    [TestMethod]
    public void given_folder_newer_than_everything_inside_when_built_then_it_keeps_its_own_date()
    {
        var tree = Build(Folder(1, 0, @"C:\", Newest), File(2, 1, "a.txt", 1, Old));

        Assert.AreEqual(Newest, tree.Root.LastModifiedUtc);
    }

    [TestMethod]
    public void given_items_when_built_then_percent_of_parent_is_size_over_parent_size_and_the_scan_root_is_100()
    {
        var tree = Build(Nested);

        Assert.AreEqual(100.0, tree.Root.PercentOfParent);
        Assert.AreEqual(50.0, Find(tree, "Users").PercentOfParent, 1e-9);
        Assert.AreEqual(50.0, Find(tree, "c.txt").PercentOfParent, 1e-9);
        Assert.AreEqual(200.0 * 100 / 300, Find(tree, @"Users\Ann\b.txt").PercentOfParent, 1e-9);
    }

    [TestMethod]
    public void given_parent_of_size_0_when_built_then_percent_of_parent_is_0_not_nan()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "Empty"), File(3, 2, "zero.txt", 0));

        Assert.AreEqual(0.0, Find(tree, "Empty").PercentOfParent);
        Assert.AreEqual(0.0, Find(tree, @"Empty\zero.txt").PercentOfParent);
    }

    [TestMethod]
    public void given_hard_link_counted_elsewhere_when_built_then_its_percent_of_parent_is_0_as_it_adds_nothing_to_the_parent()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "a"),
            File(3, 2, "carrier.bin", 4096, fileId: 7),
            Folder(4, 1, "b"),
            File(5, 4, "link.bin", 4096, fileId: 7),
            File(6, 4, "small.txt", 100));

        Assert.AreEqual(0.0, Find(tree, @"b\link.bin").PercentOfParent);
        Assert.AreEqual(100.0, Find(tree, @"b\small.txt").PercentOfParent, 1e-9);
    }

    [TestMethod]
    public void given_items_attached_one_at_a_time_when_the_tree_changes_then_counts_and_dates_update_every_ancestor()
    {
        var builder = new ItemTreeBuilder();
        builder.Add(Folder(1, 0, @"C:\"));
        builder.Add(Folder(2, 1, "Users"));
        var tree = builder.Build();

        builder.Add(Folder(3, 2, "Ann"));
        builder.Add(File(4, 3, "a.txt", 10, Newest));
        builder.Add(File(5, 1, "b.txt", 10));

        Assert.AreEqual("2|2|" + Newest.Ticks, $"{tree.Root.Files}|{tree.Root.Folders}|{tree.Root.LastModifiedUtc.Ticks}");
        Assert.AreEqual("1|1|" + Newest.Ticks, $"{Find(tree, "Users").Files}|{Find(tree, "Users").Folders}|{Find(tree, "Users").LastModifiedUtc.Ticks}");
    }

    [TestMethod]
    public void given_subtree_removed_when_the_tree_changes_then_counts_and_dates_of_every_ancestor_are_recomputed()
    {
        var tree = Build(Nested);

        tree.Remove(Find(tree, @"Users\Empty"));

        Assert.AreEqual("3|3|" + Newer.Ticks, $"{tree.Root.Files}|{tree.Root.Folders}|{tree.Root.LastModifiedUtc.Ticks}");
        Assert.AreEqual("2|2|" + Newer.Ticks, $"{Find(tree, "Users").Files}|{Find(tree, "Users").Folders}|{Find(tree, "Users").LastModifiedUtc.Ticks}");

        tree.Remove(Find(tree, @"Users\Ann"));

        Assert.AreEqual("1|1|" + Old.Ticks, $"{tree.Root.Files}|{tree.Root.Folders}|{tree.Root.LastModifiedUtc.Ticks}");
    }
}
