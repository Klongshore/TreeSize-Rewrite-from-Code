namespace SpaceTree.Core.Tests;

/// <summary>Refresh: a folder's subtree swapped for a new Walk Scan of just that folder.</summary>
[TestClass]
public sealed class ItemTreeReplaceSubtreeTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong id, ulong parentId, string name, ItemFlags extra = ItemFlags.None) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder | extra, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size, ulong fileId = 0) =>
        new(id, parentId, name, size, size * 2, Modified, ItemFlags.None, fileId);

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

    /// <summary>Every Item in the same order, with the same totals, lower bounds, flags and hard-link carriers.</summary>
    private static void AssertSameTree(ItemTree expected, ItemTree actual)
    {
        var expectedItems = Flatten(expected.Root);
        var actualItems = Flatten(actual.Root);
        CollectionAssert.AreEqual(expectedItems, actualItems);
    }

    private static List<string> Flatten(Item root)
    {
        var lines = new List<string>();
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.TryPop(out var item))
        {
            lines.Add($"{item.FullPath} disk={item.SizeOnDisk} logical={item.LogicalSize} lowerBound={item.IsLowerBound} " +
                $"flags={item.Flags} carrier={item.HardLinkCarrier?.FullPath} files={item.Files} folders={item.Folders} modified={item.LastModifiedUtc:O}");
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

    /// <summary>
    /// C:\
    ///   Users
    ///     Ann
    ///       video.mp4 2048
    ///     notes.txt 512
    ///   pagefile.sys 1024
    /// </summary>
    private static ItemTree OldTree() => Build(
        Folder(1, 0, @"C:\"),
        Folder(2, 1, "Users"),
        Folder(3, 2, "Ann"),
        File(4, 3, "video.mp4", 2048),
        File(5, 2, "notes.txt", 512),
        File(6, 1, "pagefile.sys", 1024));

    [TestMethod]
    public void given_folder_changed_on_disk_when_its_subtree_is_replaced_then_the_tree_matches_a_scan_from_scratch()
    {
        var tree = OldTree();

        // Ann's video is gone, a big download arrived and notes.txt grew.
        tree.ReplaceSubtree(Find(tree, "Users"), [
            Folder(1, 0, @"C:\Users"),
            Folder(2, 1, "Ann"),
            Folder(3, 1, "Bob"),
            File(4, 3, "setup.exe", 5000),
            File(5, 1, "notes.txt", 600),
        ]);

        AssertSameTree(
            Build(
                Folder(1, 0, @"C:\"),
                Folder(2, 1, "Users"),
                Folder(3, 2, "Ann"),
                Folder(4, 2, "Bob"),
                File(5, 4, "setup.exe", 5000),
                File(6, 2, "notes.txt", 600),
                File(7, 1, "pagefile.sys", 1024)),
            tree);
    }

    [TestMethod]
    public void given_records_in_any_order_when_a_subtree_is_replaced_then_children_still_find_their_parents()
    {
        var tree = OldTree();

        tree.ReplaceSubtree(Find(tree, "Users"), [
            File(4, 3, "setup.exe", 5000),
            Folder(3, 1, "Bob"),
            Folder(1, 0, @"C:\Users"),
        ]);

        Assert.AreEqual(5000L, Find(tree, @"Users\Bob").SizeOnDisk);
        Assert.AreEqual(6024L, tree.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_unreadable_folder_now_readable_when_its_parent_is_refreshed_then_every_ancestor_is_exact_again()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "Users"),
            Folder(3, 2, "Locked", ItemFlags.Unreadable),
            File(4, 1, "a", 5));

        tree.ReplaceSubtree(Find(tree, "Users"), [
            Folder(1, 0, @"C:\Users"),
            Folder(2, 1, "Locked"),
            File(3, 2, "secret", 70),
        ]);

        AssertSameTree(
            Build(Folder(1, 0, @"C:\"), Folder(2, 1, "Users"), Folder(3, 2, "Locked"), File(4, 3, "secret", 70), File(5, 1, "a", 5)),
            tree);
        Assert.IsFalse(tree.Root.IsLowerBound);
    }

    [TestMethod]
    public void given_refreshed_folder_itself_now_unreadable_when_replaced_then_it_and_every_ancestor_is_a_lower_bound()
    {
        var tree = OldTree();

        tree.ReplaceSubtree(Find(tree, @"Users\Ann"), [Folder(1, 0, @"C:\Users\Ann", ItemFlags.Unreadable)]);

        AssertSameTree(
            Build(
                Folder(1, 0, @"C:\"),
                Folder(2, 1, "Users"),
                Folder(3, 2, "Ann", ItemFlags.Unreadable),
                File(4, 2, "notes.txt", 512),
                File(5, 1, "pagefile.sys", 1024)),
            tree);
    }

    [TestMethod]
    public void given_hard_link_carrier_inside_the_refreshed_folder_gone_when_replaced_then_the_link_outside_carries_the_size()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "a"),
            File(3, 2, "x", 1000, fileId: 42),
            Folder(4, 1, "b"),
            File(5, 4, "x", 1000, fileId: 42));

        tree.ReplaceSubtree(Find(tree, "a"), [Folder(1, 0, @"C:\a"), File(2, 1, "y", 10)]);

        AssertSameTree(
            Build(
                Folder(1, 0, @"C:\"),
                Folder(2, 1, "a"),
                File(3, 2, "y", 10),
                Folder(4, 1, "b"),
                File(5, 4, "x", 1000, fileId: 42)),
            tree);
    }

    [TestMethod]
    public void given_new_hard_link_with_a_smaller_path_when_replaced_then_it_takes_over_as_carrier_from_outside()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "a"),
            Folder(3, 1, "b"),
            File(4, 3, "x", 1000, fileId: 42));

        tree.ReplaceSubtree(Find(tree, "a"), [Folder(1, 0, @"C:\a"), File(2, 1, "x", 1000, fileId: 42)]);

        AssertSameTree(
            Build(
                Folder(1, 0, @"C:\"),
                Folder(2, 1, "a"),
                File(3, 2, "x", 1000, fileId: 42),
                Folder(4, 1, "b"),
                File(5, 4, "x", 1000, fileId: 42)),
            tree);
    }

    [TestMethod]
    public void given_hard_links_kept_inside_and_outside_when_replaced_then_the_carrier_is_unchanged()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "a"),
            File(3, 2, "x", 1000, fileId: 42),
            Folder(4, 1, "b"),
            File(5, 4, "x", 1000, fileId: 42));

        tree.ReplaceSubtree(Find(tree, "a"), [Folder(1, 0, @"C:\a"), File(2, 1, "x", 1000, fileId: 42)]);

        Assert.AreSame(Find(tree, @"a\x"), Find(tree, @"b\x").HardLinkCarrier);
        Assert.AreEqual((1000L, 0L, 1000L), (Find(tree, "a").SizeOnDisk, Find(tree, "b").SizeOnDisk, tree.Root.SizeOnDisk));
    }

    [TestMethod]
    public void given_scan_root_refreshed_when_replaced_then_the_whole_tree_matches_a_scan_from_scratch()
    {
        var tree = OldTree();

        tree.ReplaceSubtree(tree.Root, [Folder(1, 0, @"C:\"), File(2, 1, "pagefile.sys", 4096), Folder(3, 1, "Temp")]);

        AssertSameTree(Build(Folder(1, 0, @"C:\"), File(2, 1, "pagefile.sys", 4096), Folder(3, 1, "Temp")), tree);
    }

    [TestMethod]
    public void given_sizes_changed_when_replaced_then_siblings_above_are_sorted_again()
    {
        var tree = OldTree();

        tree.ReplaceSubtree(Find(tree, "Users"), [Folder(1, 0, @"C:\Users"), File(2, 1, "tiny", 1)]);

        CollectionAssert.AreEqual(new[] { "pagefile.sys", "Users" }, tree.Root.Children!.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public void given_scan_ids_from_one_when_replaced_then_every_id_in_the_tree_stays_unique()
    {
        var tree = OldTree();

        tree.ReplaceSubtree(Find(tree, "Users"), [Folder(1, 0, @"C:\Users"), File(2, 1, "a", 1), File(3, 1, "b", 2)]);

        var ids = Flatten(tree.Root).Count;
        var unique = new HashSet<ulong>();
        var stack = new Stack<Item>([tree.Root]);
        while (stack.TryPop(out var item))
        {
            Assert.IsTrue(unique.Add(item.Id), $"Id {item.Id} is used twice");
            foreach (var child in item.Children ?? [])
            {
                stack.Push(child);
            }
        }

        Assert.AreEqual(ids, unique.Count);
    }

    [TestMethod]
    public void given_file_when_its_subtree_is_replaced_then_throws()
    {
        var tree = OldTree();

        Assert.ThrowsExactly<ArgumentException>(() =>
            tree.ReplaceSubtree(Find(tree, "pagefile.sys"), [Folder(1, 0, @"C:\pagefile.sys")]));
    }

    [TestMethod]
    public void given_folder_from_another_tree_when_its_subtree_is_replaced_then_throws()
    {
        var tree = OldTree();
        var other = OldTree();

        Assert.ThrowsExactly<ArgumentException>(() =>
            tree.ReplaceSubtree(Find(other, "Users"), [Folder(1, 0, @"C:\Users")]));
    }

    [TestMethod]
    public void given_records_without_a_scan_root_when_replaced_then_throws_and_the_tree_is_unchanged()
    {
        var tree = OldTree();
        var before = Flatten(tree.Root);

        Assert.ThrowsExactly<ArgumentException>(() => tree.ReplaceSubtree(Find(tree, "Users"), [File(2, 1, "a", 1)]));

        CollectionAssert.AreEqual(before, Flatten(tree.Root));
    }

    [TestMethod]
    public void given_folder_holding_carrier_and_unreadable_folder_when_removed_then_the_tree_matches_a_scan_from_scratch()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "a"),
            File(3, 2, "x", 1000, fileId: 42),
            Folder(4, 2, "Locked", ItemFlags.Unreadable),
            Folder(5, 1, "b"),
            File(6, 5, "x", 1000, fileId: 42),
            File(7, 1, "c", 3));

        tree.Remove(Find(tree, "a"));

        AssertSameTree(Build(Folder(1, 0, @"C:\"), Folder(2, 1, "b"), File(3, 2, "x", 1000, fileId: 42), File(4, 1, "c", 3)), tree);
    }

    [TestMethod]
    public void given_newest_file_gone_and_folder_dated_anew_when_replaced_then_last_modified_matches_a_scan_from_scratch()
    {
        var newest = Modified.AddDays(10);
        var folderDate = Modified.AddDays(3);
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "Users"),
            File(3, 2, "old", 5) with { LastModifiedUtc = newest },
            File(4, 1, "c", 3));

        tree.ReplaceSubtree(Find(tree, "Users"), [Folder(1, 0, @"C:\Users") with { LastModifiedUtc = folderDate }, File(2, 1, "a", 7)]);

        AssertSameTree(
            Build(
                Folder(1, 0, @"C:\"),
                Folder(2, 1, "Users") with { LastModifiedUtc = folderDate },
                File(3, 2, "a", 7),
                File(4, 1, "c", 3)),
            tree);
        Assert.AreEqual(folderDate, tree.Root.LastModifiedUtc);
    }
}
