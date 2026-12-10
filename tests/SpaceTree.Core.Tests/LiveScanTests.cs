using System.Globalization;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>A Scan whose records arrive in batches while <see cref="TreeViewModel.ApplyPendingRecords"/> runs.</summary>
[TestClass]
[DoNotParallelize]
public sealed class LiveScanTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly TimeSpan NoLimit = TimeSpan.MaxValue;
    private static readonly ScanRoot Root = new(@"C:\", new VolumeInfo(@"C:\", "", "NTFS", VolumeKind.Fixed, 0, 0, ""));
    private CultureInfo _originalCulture = CultureInfo.CurrentCulture;

    [TestInitialize]
    public void UseInvariantCulture()
    {
        _originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    [TestCleanup]
    public void RestoreCulture() => CultureInfo.CurrentCulture = _originalCulture;

    private static ItemRecord Folder(ulong id, ulong parentId, string name) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size) =>
        new(id, parentId, name, size, size, Modified, ItemFlags.None, 0);

    private static string[] Names(TreeViewModel viewModel) => viewModel.Rows.Select(r => r.Name).ToArray();

    private static RowViewModel Row(TreeViewModel viewModel, string name) => viewModel.Rows.Single(r => r.Name == name);

    private static (TreeViewModel ViewModel, FakeScanner Scanner, Task<ScanOutcome> Scan) StartScan()
    {
        var viewModel = new TreeViewModel();
        var scanner = new FakeScanner();
        var scan = viewModel.ScanAsync(scanner, Root);
        return (viewModel, scanner, scan);
    }

    [TestMethod]
    public void given_new_view_model_when_created_then_status_is_idle_with_no_rows()
    {
        var viewModel = new TreeViewModel();

        Assert.AreEqual(ScanStatus.Idle, viewModel.Status);
        Assert.IsEmpty(viewModel.Rows);
        Assert.IsNull(viewModel.Tree);
    }

    [TestMethod]
    public void given_scan_running_when_first_batch_applied_then_rows_appear_before_the_scan_ends()
    {
        var (viewModel, scanner, _) = StartScan();
        scanner.Add(Folder(1, 0, @"C:\"), Folder(2, 1, "Users"), File(3, 1, "pagefile.sys", 1024));

        var changed = viewModel.ApplyPendingRecords(NoLimit);

        Assert.IsTrue(changed);
        Assert.AreEqual(ScanStatus.Scanning, viewModel.Status);
        CollectionAssert.AreEqual(new[] { @"C:\", "pagefile.sys", "Users" }, Names(viewModel));
        Assert.IsTrue(viewModel.Rows[0].IsExpanded);
    }

    [TestMethod]
    public void given_nothing_pending_when_applied_then_nothing_changed()
    {
        var (viewModel, scanner, _) = StartScan();
        scanner.Add(Folder(1, 0, @"C:\"));
        viewModel.ApplyPendingRecords(NoLimit);

        var changed = viewModel.ApplyPendingRecords(NoLimit);

        Assert.IsFalse(changed);
    }

    [TestMethod]
    public void given_children_arriving_before_the_scan_root_when_root_arrives_then_they_are_shown_below_it()
    {
        var (viewModel, scanner, _) = StartScan();
        scanner.Add(File(2, 1, "a.txt", 10));
        viewModel.ApplyPendingRecords(NoLimit);
        Assert.IsEmpty(viewModel.Rows);

        scanner.Add(Folder(1, 0, @"C:\"));
        viewModel.ApplyPendingRecords(NoLimit);

        CollectionAssert.AreEqual(new[] { @"C:\", "a.txt" }, Names(viewModel));
        Assert.AreEqual(10L, viewModel.Rows[0].SizeOnDisk);
    }

    [TestMethod]
    public void given_folder_expanded_mid_scan_when_more_children_arrive_then_they_are_inserted_in_sorted_order()
    {
        var (viewModel, scanner, _) = StartScan();
        scanner.Add(Folder(1, 0, @"C:\"), Folder(2, 1, "Users"), File(3, 2, "b.txt", 200));
        viewModel.ApplyPendingRecords(NoLimit);
        viewModel.Expand(Row(viewModel, "Users"));

        scanner.Add(File(4, 2, "a.txt", 300), File(5, 2, "c.txt", 100), File(6, 1, "pagefile.sys", 50));
        viewModel.ApplyPendingRecords(NoLimit);

        CollectionAssert.AreEqual(new[] { @"C:\", "Users", "a.txt", "b.txt", "c.txt", "pagefile.sys" }, Names(viewModel));
        Assert.AreEqual(2, Row(viewModel, "a.txt").Level);
    }

    [TestMethod]
    public void given_visible_rows_when_more_records_applied_then_the_same_row_objects_stay_in_rows()
    {
        var (viewModel, scanner, _) = StartScan();
        scanner.Add(Folder(1, 0, @"C:\"), Folder(2, 1, "Users"), File(3, 2, "small.txt", 10), File(4, 1, "big.bin", 1000));
        viewModel.ApplyPendingRecords(NoLimit);
        viewModel.Expand(Row(viewModel, "Users"));
        var held = viewModel.Rows.ToArray();

        // Users grows past big.bin, so its whole block moves up.
        scanner.Add(File(5, 2, "huge.iso", 5000), File(6, 1, "new.txt", 1));
        viewModel.ApplyPendingRecords(NoLimit);

        foreach (var row in held)
        {
            Assert.IsTrue(viewModel.Rows.Contains(row), $"{row.Name} was removed or re-created");
        }

        CollectionAssert.AreEqual(
            new[] { @"C:\", "Users", "huge.iso", "small.txt", "big.bin", "new.txt" }, Names(viewModel));
    }

    [TestMethod]
    public void given_visible_folder_when_its_total_grows_then_its_size_change_is_notified()
    {
        var (viewModel, scanner, _) = StartScan();
        scanner.Add(Folder(1, 0, @"C:\"), Folder(2, 1, "Users"));
        viewModel.ApplyPendingRecords(NoLimit);
        var users = Row(viewModel, "Users");
        var changed = new List<string?>();
        users.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        scanner.Add(File(3, 2, "a.txt", 2048));
        viewModel.ApplyPendingRecords(NoLimit);

        Assert.AreEqual("2.00 KB", users.SizeOnDiskText);
        CollectionAssert.IsSubsetOf(
            new[] { nameof(RowViewModel.SizeOnDisk), nameof(RowViewModel.SizeOnDiskText), nameof(RowViewModel.HasChildren) },
            changed);
    }

    [TestMethod]
    public void given_a_small_budget_when_applied_then_records_are_drained_over_several_calls()
    {
        var (viewModel, scanner, _) = StartScan();
        scanner.Add(Folder(1, 0, @"C:\"));
        for (ulong id = 2; id < 20_002; id++)
        {
            scanner.Add(File(id, 1, $"f{id}", (long)id));
        }

        var calls = 0;
        while (viewModel.ApplyPendingRecords(TimeSpan.FromTicks(1)))
        {
            calls++;
        }

        Assert.IsGreaterThan(1, calls);
        Assert.AreEqual(20_001, viewModel.Rows.Count);
    }

    [TestMethod]
    public void given_random_records_in_random_batches_when_applied_then_tree_and_rows_match_a_from_scratch_build_after_every_batch()
    {
        var random = new Random(8);
        var records = RandomRecords(random, 10_000);
        var (viewModel, scanner, _) = StartScan();
        var applied = new List<ItemRecord>();

        for (var next = 0; next < records.Count;)
        {
            var batch = records.Skip(next).Take(random.Next(1, 800)).ToArray();
            next += batch.Length;
            scanner.Add(batch);
            applied.AddRange(batch);

            viewModel.ApplyPendingRecords(NoLimit);
            ExpandSomeFolders(viewModel, random);

            if (viewModel.Tree is not null)
            {
                var expected = BuildFromScratch(applied);
                CollectionAssert.AreEqual(Describe(expected.Root), Describe(viewModel.Tree.Root), $"after {applied.Count} records");
                CollectionAssert.AreEqual(ExpectedRows(expected, viewModel), Names(viewModel), $"rows after {applied.Count} records");
            }
        }

        Assert.IsNotNull(viewModel.Tree);
    }

    [TestMethod]
    public void given_unreadable_folders_hard_links_and_links_in_random_batches_when_applied_then_lower_bounds_and_carriers_match_a_one_shot_build_after_every_batch()
    {
        var random = new Random(9);
        var records = RandomRecords(random, 5_000).Select(r => WithAwkwardFlags(r, random)).ToList();
        var (viewModel, scanner, _) = StartScan();
        var applied = new List<ItemRecord>();

        for (var next = 0; next < records.Count;)
        {
            var batch = records.Skip(next).Take(random.Next(1, 400)).ToArray();
            next += batch.Length;
            scanner.Add(batch);
            applied.AddRange(batch);

            viewModel.ApplyPendingRecords(NoLimit);
            ExpandSomeFolders(viewModel, random);

            if (viewModel.Tree is not null)
            {
                var expected = BuildFromScratch(applied);
                CollectionAssert.AreEqual(DescribeAwkward(expected.Root), DescribeAwkward(viewModel.Tree.Root), $"after {applied.Count} records");
                var expectedById = Flatten(expected.Root).ToDictionary(i => i.Id);
                foreach (var row in viewModel.Rows)
                {
                    var same = new RowViewModel(expectedById[row.Item.Id], row.Level);
                    Assert.AreEqual(same.SizeOnDiskText, row.SizeOnDiskText, $"{row.Name} after {applied.Count} records");
                    Assert.AreEqual(same.HardLinkToolTip, row.HardLinkToolTip, $"{row.Name} after {applied.Count} records");
                    Assert.AreEqual(
                        $"{same.LogicalSizeText}|{same.PercentOfParentText}|{same.FilesText}|{same.FoldersText}|{same.LastModifiedText}",
                        $"{row.LogicalSizeText}|{row.PercentOfParentText}|{row.FilesText}|{row.FoldersText}|{row.LastModifiedText}",
                        $"{row.Name} after {applied.Count} records");
                }
            }
        }

        Assert.IsTrue(Flatten(viewModel.Tree!.Root).Any(i => i.HardLinkCarrier is not null), "the test should exercise hard links");
        Assert.IsTrue(viewModel.Tree.Root.IsLowerBound, "the test should exercise lower bounds");
    }

    /// <summary>Makes some folders Unreadable or Links, and gives files one of a few FileIds so they form hard-link groups.</summary>
    private static ItemRecord WithAwkwardFlags(ItemRecord record, Random random)
    {
        if (record.ParentId == 0)
        {
            return record;
        }

        if (record.Flags.HasFlag(ItemFlags.Folder))
        {
            return random.Next(20) switch
            {
                0 => record with { Flags = ItemFlags.Folder | ItemFlags.Unreadable },
                1 => record with { Flags = ItemFlags.Folder | ItemFlags.Link },
                _ => record,
            };
        }

        return random.Next(5) == 0 ? record with { FileId = (ulong)random.Next(1, 30) } : record;
    }

    private static IEnumerable<Item> Flatten(Item root)
    {
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.TryPop(out var item))
        {
            yield return item;
            foreach (var child in item.Children ?? [])
            {
                stack.Push(child);
            }
        }
    }

    /// <summary>Like <see cref="Describe"/>, with each Item's lower bound and hard-link carrier.</summary>
    private static List<string> DescribeAwkward(Item root) =>
        Describe(root).Zip(DisplayOrder(root), (line, item) => $"{line}|{item.IsLowerBound}|{item.HardLinkCarrier?.Id}").ToList();

    private static IEnumerable<Item> DisplayOrder(Item root)
    {
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.TryPop(out var item))
        {
            yield return item;
            if (item.Children is { } children)
            {
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }
    }

    [TestMethod]
    public async Task given_scan_finished_when_remaining_records_drained_then_status_is_completed()
    {
        var (viewModel, scanner, scan) = StartScan();
        scanner.Add(Folder(1, 0, @"C:\"), File(2, 1, "a.txt", 1));
        scanner.Finish(completed: true);
        await scan;
        Assert.AreEqual(ScanStatus.Scanning, viewModel.Status, "records are still pending");

        viewModel.ApplyPendingRecords(NoLimit);

        Assert.AreEqual(ScanStatus.Completed, viewModel.Status);
        Assert.IsFalse(viewModel.IsScanning);
        Assert.IsNull(viewModel.Banner);
        CollectionAssert.AreEqual(new[] { @"C:\", "a.txt" }, Names(viewModel));
    }

    [TestMethod]
    public async Task given_scan_running_when_cancelled_then_status_is_cancelled_with_banner_and_partial_tree_kept()
    {
        var (viewModel, scanner, scan) = StartScan();
        scanner.Add(Folder(1, 0, @"C:\"), File(2, 1, "a.txt", 1));
        viewModel.ApplyPendingRecords(NoLimit);

        viewModel.CancelScan();
        var outcome = await scan;
        viewModel.ApplyPendingRecords(NoLimit);

        Assert.IsFalse(outcome.Completed);
        Assert.AreEqual(ScanStatus.Cancelled, viewModel.Status);
        Assert.AreEqual("Scan cancelled: results incomplete", viewModel.Banner);
        CollectionAssert.AreEqual(new[] { @"C:\", "a.txt" }, Names(viewModel));
    }

    [TestMethod]
    public void given_status_changes_when_applied_then_status_and_banner_changes_are_notified()
    {
        var (viewModel, scanner, _) = StartScan();
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        scanner.Finish(completed: false);

        viewModel.ApplyPendingRecords(NoLimit);

        CollectionAssert.IsSubsetOf(
            new[] { nameof(TreeViewModel.Status), nameof(TreeViewModel.IsScanning), nameof(TreeViewModel.Banner) }, changed);
    }

    [TestMethod]
    public void given_progress_reported_when_applied_then_progress_text_shows_items_found_and_current_folder()
    {
        var (viewModel, scanner, _) = StartScan();

        scanner.Progress!.Report(new ScanProgress(123_456, @"C:\Windows\System32"));
        viewModel.ApplyPendingRecords(NoLimit);

        Assert.AreEqual(123_456L, viewModel.ItemsFound);
        Assert.AreEqual(@"C:\Windows\System32", viewModel.CurrentPath);
        Assert.AreEqual(@"Scanning… 123,456 Items, C:\Windows\System32", viewModel.ProgressText);
    }

    [TestMethod]
    public async Task given_a_scan_already_started_when_scanned_again_then_it_is_refused()
    {
        var (viewModel, _, _) = StartScan();

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => viewModel.ScanAsync(new FakeScanner(), Root));
    }

    [TestMethod]
    public async Task given_the_scanner_fails_when_scanned_then_the_error_surfaces_and_the_scan_ends_incomplete()
    {
        var (viewModel, scanner, scan) = StartScan();

        scanner.Fail(new IOException("disk gone"));

        await Assert.ThrowsExactlyAsync<IOException>(() => scan);
        viewModel.ApplyPendingRecords(NoLimit);
        Assert.AreEqual(ScanStatus.Cancelled, viewModel.Status);
        Assert.AreEqual("Scan failed: results incomplete", viewModel.Banner);
    }

    [TestMethod]
    public async Task given_scanner_finished_with_records_still_queued_when_cancelled_then_the_scan_stops_without_applying_them()
    {
        var (viewModel, scanner, scan) = StartScan();
        scanner.Add(Folder(1, 0, @"C:"), File(2, 1, "a.txt", 1));
        viewModel.ApplyPendingRecords(NoLimit);
        scanner.Add(File(3, 1, "b.txt", 1));
        scanner.Finish(completed: true);
        await scan;

        viewModel.CancelScan();
        var changed = viewModel.ApplyPendingRecords(NoLimit);

        Assert.IsFalse(changed);
        Assert.AreEqual(ScanStatus.Cancelled, viewModel.Status);
        CollectionAssert.AreEqual(new[] { @"C:", "a.txt" }, Names(viewModel));
    }

    /// <summary>A tree of random depth and width, shuffled so parents often arrive after their children.</summary>
    private static List<ItemRecord> RandomRecords(Random random, int count)
    {
        var records = new List<ItemRecord> { Folder(1, 0, @"C:\") };
        var folders = new List<ulong> { 1 };
        for (ulong id = 2; records.Count < count; id++)
        {
            var parent = folders[random.Next(folders.Count)];
            if (random.Next(4) == 0)
            {
                records.Add(Folder(id, parent, $"d{id}") with { LastModifiedUtc = Modified.AddHours(random.Next(1000)) });
                folders.Add(id);
            }
            else
            {
                // Few distinct sizes, so ties fall back to Name and keep the sort honest.
                records.Add(File(id, parent, $"f{id}", random.Next(0, 50) * 512L) with { LastModifiedUtc = Modified.AddHours(random.Next(1000)) });
            }
        }

        // Mostly in order like a real Scan, with some records swapped far out of place.
        for (var i = 0; i < count / 10; i++)
        {
            var a = random.Next(records.Count);
            var b = random.Next(records.Count);
            (records[a], records[b]) = (records[b], records[a]);
        }

        return records;
    }

    private static void ExpandSomeFolders(TreeViewModel viewModel, Random random)
    {
        foreach (var row in viewModel.Rows.Where(r => r.HasChildren && !r.IsExpanded).ToArray())
        {
            if (random.Next(3) == 0)
            {
                viewModel.Expand(row);
            }
        }
    }

    private static ItemTree BuildFromScratch(IEnumerable<ItemRecord> records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    /// <summary>Depth-first listing of every Item in display order, with its totals.</summary>
    private static List<string> Describe(Item root)
    {
        var lines = new List<string>();
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            lines.Add($"{item.Id}|{item.Name}|{item.SizeOnDisk}|{item.LogicalSize}|{item.Files}|{item.Folders}|{item.LastModifiedUtc:O}");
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

    /// <summary>The rows a fresh flattening of <paramref name="expected"/> gives with the same folders expanded.</summary>
    private static string[] ExpectedRows(ItemTree expected, TreeViewModel viewModel)
    {
        var expanded = viewModel.Rows.Where(r => r.IsExpanded).Select(r => r.Item.Id).ToHashSet();
        var names = new List<string>();
        var stack = new Stack<Item>();
        stack.Push(expected.Root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            names.Add(item.Name);
            if (expanded.Contains(item.Id) && item.Children is { } children)
            {
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }

        return names.ToArray();
    }

    /// <summary>A scanner the test drives by hand: it adds records when told and ends when finished or cancelled.</summary>
    private sealed class FakeScanner : IScanner
    {
        private readonly TaskCompletionSource<ScanOutcome> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private IItemSink? _sink;

        public IProgress<ScanProgress>? Progress { get; private set; }

        public Task<ScanOutcome> ScanAsync(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
        {
            _sink = sink;
            Progress = progress;
            ct.Register(() => Finish(completed: false));
            return _outcome.Task;
        }

        public void Add(params ItemRecord[] records)
        {
            foreach (var record in records)
            {
                _sink!.Add(record);
            }
        }

        public void Finish(bool completed) => _outcome.TrySetResult(new ScanOutcome(ScanKind.Walk, completed, Journal: null));

        public void Fail(Exception ex) => _outcome.TrySetException(ex);
    }
}
