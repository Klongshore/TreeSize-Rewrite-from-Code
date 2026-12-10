namespace SpaceTree.Core.Tests;

/// <summary>
/// Catch-up in Core: after each kind of change, the tree must equal a from-scratch build of the expected final records.
/// The volume used throughout: the Scan Root C:\ (file id 5) holds folder A (10) with a.txt (20) and b.bin (21), an empty
/// folder B (11) and root.txt (22). Ids equal file ids, to keep the records readable.
/// </summary>
[TestClass]
public sealed class CatchUpReconcilerTests
{
    private const ulong Root = 5;
    private const ulong FolderA = 10;
    private const ulong FolderB = 11;
    private const ulong AText = 20;
    private const ulong BBin = 21;
    private const ulong RootText = 22;

    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly DateTime Later = new(2026, 6, 7, 8, 9, 10, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong fileId, ulong parentId, string name, DateTime? modified = null, ItemFlags extra = ItemFlags.None) =>
        new(fileId, parentId, name, 0, 0, modified ?? Modified, ItemFlags.Folder | extra, fileId);

    private static ItemRecord File(ulong fileId, ulong parentId, string name, long size, DateTime? modified = null, ulong? id = null) =>
        new(id ?? fileId, parentId, name, size, size * 2, modified ?? Modified, ItemFlags.None, fileId);

    private static ItemRecord ScanRoot(ulong fileId, string name) =>
        new(fileId, 0, name, 0, 0, Modified, ItemFlags.Folder, fileId);

    private static List<ItemRecord> Volume() =>
    [
        ScanRoot(Root, @"C:\"),
        Folder(FolderA, Root, "A"),
        File(AText, FolderA, "a.txt", 1000),
        File(BBin, FolderA, "b.bin", 4096),
        Folder(FolderB, Root, "B"),
        File(RootText, Root, "root.txt", 500),
    ];

    private static ItemTree Build(IEnumerable<ItemRecord> records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    private static FileState Gone(ulong fileId) =>
        new(fileId, Exists: false, [], 0, 0, DateTime.MinValue, ItemFlags.None);

    private static FileState FileNow(ulong fileId, long size, DateTime? modified = null, params (ulong Parent, string Name)[] names) =>
        new(fileId, Exists: true, names, size, size * 2, modified ?? Modified, ItemFlags.None);

    private static FileState FolderNow(ulong fileId, DateTime? modified = null, params (ulong Parent, string Name)[] names) =>
        new(fileId, Exists: true, names, 0, 0, modified ?? Modified, ItemFlags.Folder);

    /// <summary>Applies the states to the starting tree and asserts it equals a build of <paramref name="expected"/>.</summary>
    private static CatchUpResult AssertCatchUp(
        IEnumerable<ItemRecord> start, IReadOnlyList<FileState> states, IEnumerable<ItemRecord> expected, IReadOnlySet<ulong>? created = null)
    {
        var tree = Build(start);
        var result = CatchUpReconciler.Apply(tree, states, created);
        CollectionAssert.AreEqual(Flatten(Build(expected).Root), Flatten(tree.Root));
        return result;
    }

    private static List<string> Flatten(Item root)
    {
        var lines = new List<string>();
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.TryPop(out var item))
        {
            lines.Add($"{item.FullPath} disk={item.SizeOnDisk} logical={item.LogicalSize} own={item.OwnSizeOnDisk}/{item.OwnLogicalSize} " +
                $"lowerBound={item.IsLowerBound} flags={item.Flags} fileId={item.FileId} carrier={item.HardLinkCarrier?.FullPath} " +
                $"files={item.Files} folders={item.Folders} modified={item.LastModifiedUtc:O} percent={item.PercentOfParent:F4}");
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

    private static List<ItemRecord> Without(params ulong[] fileIds) =>
        Volume().Where(r => !fileIds.Contains(r.FileId)).ToList();

    [TestMethod]
    public void given_a_new_file_when_caught_up_then_it_is_added_and_totals_grow()
    {
        List<ItemRecord> expected = [.. Volume(), File(30, FolderA, "new.txt", 7000, Later)];

        AssertCatchUp(Volume(), [FileNow(30, 7000, Later, (FolderA, "new.txt"))], expected);
    }

    [TestMethod]
    public void given_a_new_folder_with_a_file_in_it_when_caught_up_then_both_are_added_whatever_the_order()
    {
        List<ItemRecord> expected = [.. Volume(), Folder(40, FolderB, "sub", Later), File(41, 40, "inside.dat", 300, Later)];
        List<FileState> states =
        [
            FileNow(41, 300, Later, (40, "inside.dat")),
            FolderNow(40, Later, (FolderB, "sub")),
        ];

        AssertCatchUp(Volume(), states, expected, created: new HashSet<ulong> { 40, 41 });
    }

    [TestMethod]
    public void given_a_deleted_file_when_caught_up_then_it_is_removed_and_totals_shrink()
    {
        AssertCatchUp(Volume(), [Gone(BBin)], Without(BBin));
    }

    [TestMethod]
    public void given_a_deleted_folder_with_children_when_caught_up_then_the_whole_subtree_goes()
    {
        AssertCatchUp(Volume(), [Gone(FolderA)], Without(FolderA, AText, BBin));
    }

    [TestMethod]
    public void given_a_deleted_folder_and_its_deleted_children_when_caught_up_then_the_subtree_goes_once()
    {
        AssertCatchUp(Volume(), [Gone(AText), Gone(FolderA), Gone(BBin)], Without(FolderA, AText, BBin));
    }

    [TestMethod]
    public void given_a_renamed_file_when_caught_up_then_it_has_the_new_name()
    {
        List<ItemRecord> expected = [.. Without(AText), File(AText, FolderA, "renamed.txt", 1000)];

        AssertCatchUp(Volume(), [FileNow(AText, 1000, Modified, (FolderA, "renamed.txt"))], expected);
    }

    [TestMethod]
    public void given_a_file_moved_between_folders_when_caught_up_then_it_is_in_the_new_folder()
    {
        List<ItemRecord> expected = [.. Without(AText), File(AText, FolderB, "a.txt", 1000)];

        AssertCatchUp(Volume(), [FileNow(AText, 1000, Modified, (FolderB, "a.txt"))], expected);
    }

    [TestMethod]
    public void given_a_folder_renamed_and_moved_when_caught_up_then_its_subtree_comes_along()
    {
        List<ItemRecord> expected =
        [
            ScanRoot(Root, @"C:\"),
            Folder(FolderB, Root, "B"),
            Folder(FolderA, FolderB, "A-moved"),
            File(AText, FolderA, "a.txt", 1000),
            File(BBin, FolderA, "b.bin", 4096),
            File(RootText, Root, "root.txt", 500),
        ];

        AssertCatchUp(Volume(), [FolderNow(FolderA, Modified, (FolderB, "A-moved"))], expected);
    }

    [TestMethod]
    public void given_a_folder_moved_below_a_folder_that_moves_too_when_caught_up_then_both_end_up_right()
    {
        // B is moved below A while A is moved below the new folder N (created in the root), reported children-first.
        List<ItemRecord> expected =
        [
            ScanRoot(Root, @"C:\"),
            Folder(50, Root, "N", Later),
            Folder(FolderA, 50, "A"),
            Folder(FolderB, FolderA, "B"),
            File(AText, FolderA, "a.txt", 1000),
            File(BBin, FolderA, "b.bin", 4096),
            File(RootText, Root, "root.txt", 500),
        ];
        List<FileState> states =
        [
            FolderNow(FolderB, Modified, (FolderA, "B")),
            FolderNow(FolderA, Modified, (50, "A")),
            FolderNow(50, Later, (Root, "N")),
        ];

        AssertCatchUp(Volume(), states, expected, created: new HashSet<ulong> { 50 });
    }

    [TestMethod]
    public void given_a_folder_moved_below_its_own_child_after_the_child_left_when_caught_up_then_the_swap_works()
    {
        // A\C is moved to the root and A then moved below C.
        List<ItemRecord> start = [.. Volume(), Folder(60, FolderA, "C")];
        List<ItemRecord> expected =
        [
            ScanRoot(Root, @"C:\"),
            Folder(60, Root, "C"),
            Folder(FolderA, 60, "A"),
            File(AText, FolderA, "a.txt", 1000),
            File(BBin, FolderA, "b.bin", 4096),
            Folder(FolderB, Root, "B"),
            File(RootText, Root, "root.txt", 500),
        ];
        List<FileState> states =
        [
            FolderNow(FolderA, Modified, (60, "A")),
            FolderNow(60, Modified, (Root, "C")),
        ];

        AssertCatchUp(start, states, expected);
    }

    [TestMethod]
    public void given_a_file_that_grew_when_caught_up_then_the_totals_above_it_grow_and_siblings_are_resorted()
    {
        List<ItemRecord> expected = [.. Without(AText), File(AText, FolderA, "a.txt", 9000, Later)];

        AssertCatchUp(Volume(), [FileNow(AText, 9000, Later, (FolderA, "a.txt"))], expected);
    }

    [TestMethod]
    public void given_a_file_that_got_older_when_caught_up_then_the_folder_dates_follow()
    {
        List<ItemRecord> start = [.. Without(AText), File(AText, FolderA, "a.txt", 1000, Later)];
        var older = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        List<ItemRecord> expected = [.. Without(AText), File(AText, FolderA, "a.txt", 1000, older)];

        AssertCatchUp(start, [FileNow(AText, 1000, older, (FolderA, "a.txt"))], expected);
    }

    [TestMethod]
    public void given_a_folder_whose_own_date_changed_when_caught_up_then_the_date_is_updated()
    {
        List<ItemRecord> expected = [.. Without(FolderB), Folder(FolderB, Root, "B", Later)];

        AssertCatchUp(Volume(), [FolderNow(FolderB, Later, (Root, "B"))], expected);
    }

    [TestMethod]
    public void given_a_hard_link_added_when_caught_up_then_the_new_name_is_a_link_and_the_carrier_is_the_smallest_path()
    {
        // a.txt also gets the name B\z.txt: A\a.txt stays the carrier (A sorts before B).
        List<ItemRecord> start = Volume();
        List<ItemRecord> expected = [.. Volume(), File(AText, FolderB, "z.txt", 1000, id: 900)];
        List<FileState> states = [FileNow(AText, 1000, Modified, (FolderA, "a.txt"), (FolderB, "z.txt"))];

        AssertCatchUp(start, states, expected);
    }

    [TestMethod]
    public void given_a_hard_link_added_that_sorts_first_when_caught_up_then_it_becomes_the_carrier()
    {
        // a.txt gets the extra name C:\0.txt, which sorts before C:\A\a.txt, so the new name carries the size.
        List<ItemRecord> expected = [.. Volume(), File(AText, Root, "0.txt", 1000, id: 900)];
        List<FileState> states = [FileNow(AText, 1000, Modified, (FolderA, "a.txt"), (Root, "0.txt"))];

        AssertCatchUp(Volume(), states, expected);
    }

    [TestMethod]
    public void given_a_hard_link_removed_when_caught_up_then_the_other_name_counts_again()
    {
        List<ItemRecord> start = [.. Volume(), File(AText, FolderB, "link.txt", 1000, id: 900)];

        AssertCatchUp(start, [FileNow(AText, 1000, Modified, (FolderB, "link.txt"))], [.. Without(AText), File(AText, FolderB, "link.txt", 1000)]);
    }

    [TestMethod]
    public void given_a_file_that_grew_while_hard_linked_when_caught_up_then_every_name_has_the_new_size()
    {
        List<ItemRecord> start = [.. Volume(), File(AText, FolderB, "link.txt", 1000, id: 900)];
        List<ItemRecord> expected = [.. Without(AText), File(AText, FolderA, "a.txt", 5000), File(AText, FolderB, "link.txt", 5000, id: 900)];
        List<FileState> states = [FileNow(AText, 5000, Modified, (FolderA, "a.txt"), (FolderB, "link.txt"))];

        AssertCatchUp(start, states, expected);
    }

    [TestMethod]
    public void given_a_file_moved_into_the_scan_root_when_caught_up_then_it_is_added()
    {
        // The Scan Root is folder A; folder B (outside) isn't in the tree.
        List<ItemRecord> start = [ScanRoot(FolderA, @"C:\A"), File(AText, FolderA, "a.txt", 1000)];
        List<ItemRecord> expected = [.. start, File(70, FolderA, "moved-in.txt", 250)];

        AssertCatchUp(start, [FileNow(70, 250, Modified, (FolderA, "moved-in.txt"))], expected);
    }

    [TestMethod]
    public void given_a_file_moved_out_of_the_scan_root_when_caught_up_then_it_is_removed()
    {
        List<ItemRecord> start = [ScanRoot(FolderA, @"C:\A"), File(AText, FolderA, "a.txt", 1000), File(BBin, FolderA, "b.bin", 4096)];

        AssertCatchUp(start, [FileNow(BBin, 4096, Modified, (FolderB, "b.bin"))], [ScanRoot(FolderA, @"C:\A"), File(AText, FolderA, "a.txt", 1000)]);
    }

    [TestMethod]
    public void given_a_folder_moved_out_of_the_scan_root_when_caught_up_then_its_subtree_goes_with_it()
    {
        List<ItemRecord> start = [ScanRoot(Root, @"C:\"), Folder(FolderA, Root, "A"), File(AText, FolderA, "a.txt", 1000)];

        AssertCatchUp(start, [FolderNow(FolderA, Modified, (99, "A"))], [ScanRoot(Root, @"C:\")]);
    }

    [TestMethod]
    public void given_an_empty_folder_created_by_a_move_into_the_scan_root_when_caught_up_then_it_is_added_without_a_full_scan()
    {
        List<ItemRecord> start = [ScanRoot(FolderA, @"C:\A"), File(AText, FolderA, "a.txt", 1000)];
        List<ItemRecord> expected = [.. start, Folder(80, FolderA, "fresh")];

        var result = AssertCatchUp(start, [FolderNow(80, Modified, (FolderA, "fresh"))], expected, created: new HashSet<ulong> { 80 });

        Assert.IsFalse(result.NeedsFullScan);
    }

    [TestMethod]
    public void given_an_existing_folder_moved_into_the_scan_root_when_caught_up_then_a_full_scan_is_asked_for()
    {
        // Its contents are unknown to the tree and the journal has no records for them.
        List<ItemRecord> start = [ScanRoot(FolderA, @"C:\A")];

        var result = CatchUpReconciler.Apply(Build(start), [FolderNow(80, Modified, (FolderA, "from-outside"))], new HashSet<ulong>());

        Assert.IsTrue(result.NeedsFullScan);
    }

    [TestMethod]
    public void given_the_scan_root_deleted_when_caught_up_then_a_full_scan_is_asked_for()
    {
        var result = CatchUpReconciler.Apply(Build(Volume()), [Gone(Root)]);

        Assert.IsTrue(result.NeedsFullScan);
    }

    [TestMethod]
    public void given_a_file_replaced_by_a_folder_under_the_same_file_id_when_caught_up_then_it_is_a_folder_now()
    {
        List<ItemRecord> expected = [.. Without(RootText), Folder(RootText, Root, "root.txt", Later)];

        AssertCatchUp(Volume(), [FolderNow(RootText, Later, (Root, "root.txt"))], expected, created: new HashSet<ulong> { RootText });
    }

    [TestMethod]
    public void given_a_state_with_no_names_when_caught_up_then_the_file_is_removed()
    {
        AssertCatchUp(Volume(), [FileNow(RootText, 500)], Without(RootText));
    }

    [TestMethod]
    public void given_a_name_below_a_link_when_caught_up_then_it_is_skipped_because_links_are_never_followed()
    {
        List<ItemRecord> start = [.. Volume(), Folder(90, Root, "junction", extra: ItemFlags.Link)];

        AssertCatchUp(start, [FileNow(91, 10, Modified, (90, "inside.txt"))], start);
    }

    [TestMethod]
    public void given_an_unreadable_folder_that_is_now_seen_into_when_caught_up_then_it_is_no_longer_a_lower_bound()
    {
        List<ItemRecord> start = [.. Without(FolderB), Folder(FolderB, Root, "B", extra: ItemFlags.Unreadable)];

        var tree = Build(start);
        Assert.IsTrue(tree.Root.IsLowerBound);

        CatchUpReconciler.Apply(tree, [new FileState(FolderB, true, [(Root, "B")], 0, 0, Modified, ItemFlags.Folder)]);

        Assert.IsFalse(tree.Root.IsLowerBound);
    }

    [TestMethod]
    public void given_many_changes_when_caught_up_then_new_items_get_ids_unique_in_the_tree()
    {
        var tree = Build(Volume());

        CatchUpReconciler.Apply(tree, [FileNow(30, 1, Modified, (FolderA, "n1")), FileNow(31, 1, Modified, (FolderA, "n2")), FileNow(AText, 5, Later, (FolderA, "a.txt"))]);

        var ids = Flatten2(tree.Root).Select(i => i.Id).ToList();
        Assert.HasCount(ids.Distinct().Count(), ids);
    }

    private static IEnumerable<Item> Flatten2(Item root)
    {
        yield return root;
        foreach (var child in root.Children ?? [])
        {
            foreach (var item in Flatten2(child))
            {
                yield return item;
            }
        }
    }
}
