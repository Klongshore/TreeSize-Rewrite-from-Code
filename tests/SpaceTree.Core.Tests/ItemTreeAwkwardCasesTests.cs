namespace SpaceTree.Core.Tests;

/// <summary>Unreadable Folders, Links and hard-link groups in the Item tree.</summary>
[TestClass]
public sealed class ItemTreeAwkwardCasesTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong id, ulong parentId, string name, ItemFlags extra = ItemFlags.None) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder | extra, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size, ulong fileId = 0, ItemFlags flags = ItemFlags.None) =>
        new(id, parentId, name, size, size * 2, Modified, flags, fileId);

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
            item = item.Children!.Single(i => i.Name == name);
        }

        return item;
    }

    [TestMethod]
    public void given_unreadable_folder_when_built_then_it_and_every_ancestor_is_a_lower_bound()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "Users"),
            Folder(3, 2, "Locked", ItemFlags.Unreadable),
            Folder(4, 1, "Windows"),
            File(5, 4, "a.dll", 100));

        Assert.IsTrue(Find(tree, @"Users\Locked").IsLowerBound);
        Assert.IsTrue(Find(tree, "Users").IsLowerBound);
        Assert.IsTrue(tree.Root.IsLowerBound);
        Assert.IsFalse(Find(tree, "Windows").IsLowerBound);
        Assert.IsFalse(Find(tree, @"Windows\a.dll").IsLowerBound);
    }

    [TestMethod]
    public void given_no_unreadable_folder_when_built_then_nothing_is_a_lower_bound()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "Users"), File(3, 2, "a", 5));

        Assert.IsFalse(tree.Root.IsLowerBound);
        Assert.IsFalse(Find(tree, "Users").IsLowerBound);
    }

    [TestMethod]
    public void given_link_record_with_a_size_when_built_then_it_has_size_0_and_adds_nothing_to_totals()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            new ItemRecord(2, 1, "link.txt", 4096, 5000, Modified, ItemFlags.Link, 7),
            File(3, 1, "real.bin", 100));

        var link = Find(tree, "link.txt");
        Assert.AreEqual((0L, 0L), (link.SizeOnDisk, link.LogicalSize));
        Assert.AreEqual((100L, 200L), (tree.Root.SizeOnDisk, tree.Root.LogicalSize));
    }

    [TestMethod]
    public void given_folder_link_with_records_below_it_when_built_then_it_has_no_children()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "Junction", ItemFlags.Link),
            File(3, 2, "inside.bin", 100));

        var junction = Find(tree, "Junction");
        Assert.IsNull(junction.Children);
        Assert.AreEqual(0L, tree.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_two_links_to_one_file_in_different_folders_when_built_then_their_common_ancestor_counts_it_once()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "B"),
            File(3, 2, "file.bin", 1000, fileId: 42),
            Folder(4, 1, "a"),
            File(5, 4, "link.bin", 1000, fileId: 42));

        Assert.AreEqual((1000L, 2000L), (tree.Root.SizeOnDisk, tree.Root.LogicalSize));
    }

    [TestMethod]
    public void given_two_hard_links_when_built_then_the_smallest_path_ignoring_case_carries_the_size()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "B"),
            File(3, 2, "file.bin", 1000, fileId: 42),
            Folder(4, 1, "a"),
            File(5, 4, "link.bin", 1000, fileId: 42));

        var carrier = Find(tree, @"a\link.bin");
        var other = Find(tree, @"B\file.bin");
        Assert.IsNull(carrier.HardLinkCarrier);
        Assert.AreSame(carrier, other.HardLinkCarrier);
        Assert.AreEqual(1000L, Find(tree, "a").SizeOnDisk);
        Assert.AreEqual(0L, Find(tree, "B").SizeOnDisk);
    }

    [TestMethod]
    public void given_non_carrier_hard_link_when_built_then_it_still_shows_its_own_size()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            File(2, 1, "b.bin", 1000, fileId: 42),
            File(3, 1, "a.bin", 1000, fileId: 42));

        var other = Find(tree, "b.bin");
        Assert.AreEqual((1000L, 2000L), (other.SizeOnDisk, other.LogicalSize));
        Assert.AreEqual(1000L, tree.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_files_with_file_id_0_when_built_then_they_are_never_grouped()
    {
        var tree = Build(Folder(1, 0, @"C:\"), File(2, 1, "a", 10), File(3, 1, "b", 10));

        Assert.AreEqual(20L, tree.Root.SizeOnDisk);
        Assert.IsNull(Find(tree, "b").HardLinkCarrier);
    }

    [TestMethod]
    public void given_hard_link_records_in_any_order_when_built_then_the_same_link_carries_the_size()
    {
        ItemRecord[] records =
        [
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "z"),
            File(3, 2, "x", 500, fileId: 9),
            File(4, 1, "Y", 500, fileId: 9),
            File(5, 1, "y2", 500, fileId: 9),
        ];

        foreach (var order in new[] { records, records.Reverse().ToArray() })
        {
            var tree = Build(order);

            Assert.AreEqual(500L, tree.Root.SizeOnDisk);
            Assert.IsNull(Find(tree, "Y").HardLinkCarrier);
            Assert.AreSame(Find(tree, "Y"), Find(tree, @"z\x").HardLinkCarrier);
        }
    }

    [TestMethod]
    public void given_carrier_removed_when_the_tree_changes_then_its_size_moves_to_the_remaining_link()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "B"),
            File(3, 2, "file.bin", 1000, fileId: 42),
            Folder(4, 1, "a"),
            File(5, 4, "link.bin", 1000, fileId: 42));

        tree.Remove(Find(tree, @"a\link.bin"));

        var remaining = Find(tree, @"B\file.bin");
        Assert.IsNull(remaining.HardLinkCarrier);
        Assert.AreEqual((1000L, 2000L), (Find(tree, "B").SizeOnDisk, Find(tree, "B").LogicalSize));
        Assert.AreEqual(0L, Find(tree, "a").SizeOnDisk);
        Assert.AreEqual(1000L, tree.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_folder_holding_the_carrier_removed_when_the_tree_changes_then_the_next_smallest_path_carries_it()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "a"),
            File(3, 2, "x", 1000, fileId: 42),
            Folder(4, 1, "b"),
            File(5, 4, "x", 1000, fileId: 42),
            Folder(6, 1, "c"),
            File(7, 6, "x", 1000, fileId: 42));

        tree.Remove(Find(tree, "a"));

        Assert.AreEqual(1000L, Find(tree, "b").SizeOnDisk);
        Assert.AreEqual(0L, Find(tree, "c").SizeOnDisk);
        Assert.AreSame(Find(tree, @"b\x"), Find(tree, @"c\x").HardLinkCarrier);
        Assert.AreEqual(1000L, tree.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_non_carrier_removed_when_the_tree_changes_then_totals_stay_and_the_last_link_is_ungrouped()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            File(2, 1, "a", 1000, fileId: 42),
            File(3, 1, "b", 1000, fileId: 42),
            File(4, 1, "other", 5));

        tree.Remove(Find(tree, "b"));

        Assert.AreEqual(1005L, tree.Root.SizeOnDisk);
        Assert.IsNull(Find(tree, "a").HardLinkCarrier);
    }

    [TestMethod]
    public void given_the_only_unreadable_folder_removed_when_the_tree_changes_then_ancestors_are_exact_again()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "Users"),
            Folder(3, 2, "Locked", ItemFlags.Unreadable),
            Folder(4, 1, "Other"),
            Folder(5, 4, "Locked", ItemFlags.Unreadable));

        tree.Remove(Find(tree, @"Users\Locked"));

        Assert.IsFalse(Find(tree, "Users").IsLowerBound);
        Assert.IsTrue(tree.Root.IsLowerBound, "Other still holds an Unreadable Folder");

        tree.Remove(Find(tree, "Other"));

        Assert.IsFalse(tree.Root.IsLowerBound);
    }

    /// <summary>Adds one Item to a built tree the way an incremental add does: attach, then <see cref="ItemTree.OnAttached"/>.</summary>
    private static Item Attach(ItemTree tree, Item parent, ItemRecord record)
    {
        var item = new Item(record);
        parent.AddChild(item);
        tree.OnAttached(item);
        return item;
    }

    [TestMethod]
    public void given_hard_link_with_a_smaller_path_attached_later_when_the_tree_changes_then_the_size_moves_to_it()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "b"),
            File(3, 2, "x", 1000, fileId: 42),
            Folder(4, 1, "a"));

        var link = Attach(tree, Find(tree, "a"), File(5, 4, "x", 1000, fileId: 42));

        Assert.IsNull(link.HardLinkCarrier);
        Assert.AreSame(link, Find(tree, @"b\x").HardLinkCarrier);
        Assert.AreEqual((1000L, 2000L), (Find(tree, "a").SizeOnDisk, Find(tree, "a").LogicalSize));
        Assert.AreEqual((0L, 0L), (Find(tree, "b").SizeOnDisk, Find(tree, "b").LogicalSize));
        Assert.AreEqual((1000L, 2000L), (tree.Root.SizeOnDisk, tree.Root.LogicalSize));
    }

    [TestMethod]
    public void given_hard_link_with_a_larger_path_attached_later_when_the_tree_changes_then_it_adds_nothing()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "a"),
            File(3, 2, "x", 1000, fileId: 42),
            Folder(4, 1, "b"));

        var link = Attach(tree, Find(tree, "b"), File(5, 4, "x", 1000, fileId: 42));

        Assert.AreSame(Find(tree, @"a\x"), link.HardLinkCarrier);
        Assert.AreEqual(0L, Find(tree, "b").SizeOnDisk);
        Assert.AreEqual(1000L, tree.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_unreadable_folder_attached_later_when_the_tree_changes_then_every_ancestor_becomes_a_lower_bound()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "Users"), File(3, 2, "a", 5));

        Attach(tree, Find(tree, "Users"), Folder(4, 2, "Locked", ItemFlags.Unreadable));

        Assert.IsTrue(Find(tree, "Users").IsLowerBound);
        Assert.IsTrue(tree.Root.IsLowerBound);
        Assert.AreEqual(5L, tree.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_files_with_the_invalid_file_id_when_built_then_they_are_never_grouped()
    {
        var tree = Build(Folder(1, 0, @"C:\"), File(2, 1, "a", 10, fileId: ulong.MaxValue), File(3, 1, "b", 10, fileId: ulong.MaxValue));

        Assert.AreEqual(20L, tree.Root.SizeOnDisk);
        Assert.IsNull(Find(tree, "b").HardLinkCarrier);
    }

    [TestMethod]
    public void given_folder_with_children_when_attached_then_throws()
    {
        var tree = Build(Folder(1, 0, @"C:\"));
        var folder = new Item(Folder(2, 1, "Full"));
        folder.AddChild(new Item(File(3, 2, "a", 10)));
        tree.Root.AddChild(folder);

        Assert.ThrowsExactly<ArgumentException>(() => tree.OnAttached(folder));
    }

    [TestMethod]
    public void given_scan_root_when_removed_then_throws()
    {
        var tree = Build(Folder(1, 0, @"C:\"));

        Assert.ThrowsExactly<ArgumentException>(() => tree.Remove(tree.Root));
    }
}
