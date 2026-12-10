using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>The Filter: matches plus the folders above them, real sizes, expansion, clearing and live updates.</summary>
[TestClass]
[DoNotParallelize]
public sealed class TreeViewModelFilterTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly VolumeInfo Volume = new(@"C:\", "System", "NTFS", VolumeKind.Fixed, 1000, 500, "NTFS-1");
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

    private static ItemRecord File(ulong id, ulong parentId, string name, long size, ulong fileId = 0) =>
        new(id, parentId, name, size, size, Modified, ItemFlags.None, fileId);

    private static ItemTree Build(params ItemRecord[] records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    /// <summary>C:\ holds docs (a.txt, b.log), pics (c.jpg, sub\d.txt) and e.txt.</summary>
    private static ItemTree SampleTree() => Build(
        Folder(1, 0, @"C:\"),
        Folder(2, 1, "docs"),
        File(3, 2, "a.txt", 100),
        File(4, 2, "b.log", 200),
        Folder(5, 1, "pics"),
        File(6, 5, "c.jpg", 400),
        Folder(7, 5, "sub"),
        File(8, 7, "d.txt", 800),
        File(9, 1, "e.txt", 1600));

    private static string[] Names(TreeViewModel view) => [.. view.Rows.Select(r => r.Name)];

    private static RowViewModel RowNamed(TreeViewModel view, string name) => view.Rows.Single(r => r.Name == name);

    [TestMethod]
    public void given_filter_when_set_then_rows_are_the_matches_and_the_folders_above_them()
    {
        var view = new TreeViewModel(SampleTree());

        view.SetFilter("*.txt");

        CollectionAssert.AreEquivalent(new[] { @"C:\", "docs", "a.txt", "pics", "sub", "d.txt", "e.txt" }, Names(view));
    }

    [TestMethod]
    public void given_filter_when_set_then_sizes_stay_the_real_sizes()
    {
        var view = new TreeViewModel(SampleTree());

        view.SetFilter("*.txt");

        Assert.AreEqual(300L, RowNamed(view, "docs").SizeOnDisk);
        Assert.AreEqual(1200L, RowNamed(view, "pics").SizeOnDisk);
        Assert.AreEqual(3100L, RowNamed(view, @"C:\").SizeOnDisk);
    }

    [TestMethod]
    public void given_filter_when_set_then_folders_above_matches_are_expanded()
    {
        var view = new TreeViewModel(SampleTree());

        view.SetFilter("d.txt");

        Assert.IsTrue(RowNamed(view, "pics").IsExpanded);
        Assert.IsTrue(RowNamed(view, "sub").IsExpanded);
        CollectionAssert.AreEqual(new[] { @"C:\", "pics", "sub", "d.txt" }, Names(view));
    }

    [TestMethod]
    public void given_matching_folder_with_no_matches_below_when_filtered_then_it_is_shown_but_not_expanded()
    {
        var view = new TreeViewModel(SampleTree());

        view.SetFilter("docs");

        var docs = RowNamed(view, "docs");
        Assert.IsFalse(docs.IsExpanded);
        CollectionAssert.AreEqual(new[] { @"C:\", "docs" }, Names(view));
    }

    [TestMethod]
    public void given_matching_folder_with_matches_below_when_filtered_then_it_is_expanded()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "x.old"), File(3, 2, "y.old", 5), File(4, 2, "z.txt", 6));
        var view = new TreeViewModel(tree);

        view.SetFilter("*.old");

        Assert.IsTrue(RowNamed(view, "x.old").IsExpanded);
        CollectionAssert.AreEqual(new[] { @"C:\", "x.old", "y.old" }, Names(view));
    }

    [TestMethod]
    public void given_more_matches_than_the_limit_when_filtered_then_folders_stay_collapsed_with_counts()
    {
        var view = new TreeViewModel(SampleTree()) { ExpandLimit = 2 };

        view.SetFilter("*.txt");

        CollectionAssert.AreEquivalent(new[] { @"C:\", "docs", "pics", "e.txt" }, Names(view));
        Assert.IsFalse(RowNamed(view, "pics").IsExpanded);
        Assert.AreEqual("(2 matches)", RowNamed(view, "pics").MatchCountText);
        Assert.AreEqual("(1 match)", RowNamed(view, "docs").MatchCountText);
        Assert.IsNull(RowNamed(view, "e.txt").MatchCountText);
    }

    [TestMethod]
    public void given_collapsed_folder_over_the_limit_when_expanded_by_hand_then_only_visible_children_show()
    {
        var view = new TreeViewModel(SampleTree()) { ExpandLimit = 0 };
        view.SetFilter("*.txt");

        view.Expand(RowNamed(view, "pics"));

        CollectionAssert.AreEquivalent(new[] { @"C:\", "docs", "pics", "sub", "e.txt" }, Names(view));
    }

    [TestMethod]
    public void given_matches_within_the_limit_when_filtered_then_no_match_counts_are_shown()
    {
        var view = new TreeViewModel(SampleTree());

        view.SetFilter("*.txt");

        Assert.IsTrue(view.Rows.All(r => r.MatchCountText is null));
    }

    [TestMethod]
    public void given_filter_when_sorted_then_the_filter_stays()
    {
        var view = new TreeViewModel(SampleTree());
        view.SetFilter("*.txt");

        view.SortBy(SortColumn.Name);

        CollectionAssert.AreEqual(new[] { @"C:\", "docs", "a.txt", "e.txt", "pics", "sub", "d.txt" }, Names(view));
        Assert.IsTrue(view.IsFiltered);
    }

    [TestMethod]
    public void given_filter_when_set_then_summary_counts_matches_and_their_size()
    {
        var view = new TreeViewModel(SampleTree());

        view.SetFilter("*.txt");

        Assert.AreEqual("3 matches, 2.44 KB on disk", view.FilterSummary);
        Assert.AreEqual("*.txt", view.FilterPattern);
    }

    [TestMethod]
    public void given_no_matches_when_filtered_then_summary_says_so()
    {
        var view = new TreeViewModel(SampleTree());

        view.SetFilter("zzz");

        Assert.AreEqual("No matches", view.FilterSummary);
        CollectionAssert.AreEqual(new[] { @"C:\" }, Names(view));
    }

    [TestMethod]
    public void given_match_inside_a_matching_folder_when_summarised_then_it_is_counted_once()
    {
        var tree = Build(Folder(1, 0, @"C:\"), Folder(2, 1, "old"), File(3, 2, "old.bin", 1024), File(4, 2, "x.bin", 1024));
        var view = new TreeViewModel(tree);

        view.SetFilter("old");

        // The folder (2 KB) and the file inside it (1 KB) both match: only the folder counts.
        Assert.AreEqual("2 matches, 2.00 KB on disk", view.FilterSummary);
    }

    [TestMethod]
    public void given_hard_link_copy_when_summarised_then_it_counts_as_zero()
    {
        var tree = Build(
            Folder(1, 0, @"C:\"),
            Folder(2, 1, "a"),
            File(3, 2, "one.dat", 1024, fileId: 42),
            Folder(4, 1, "b"),
            File(5, 4, "two.dat", 1024, fileId: 42));
        var view = new TreeViewModel(tree);

        view.SetFilter("*.dat");

        Assert.AreEqual("2 matches, 1.00 KB on disk", view.FilterSummary);
    }

    [TestMethod]
    public void given_filter_when_cleared_then_the_earlier_expanded_folders_and_selection_return()
    {
        var view = new TreeViewModel(SampleTree());
        view.Expand(RowNamed(view, "docs"));
        view.SelectedRow = RowNamed(view, "b.log");
        view.SelectedRows.Add(view.SelectedRow);
        var before = Names(view);
        view.SetFilter("d.txt");

        view.SetFilter(null);

        CollectionAssert.AreEqual(before, Names(view));
        Assert.AreEqual("b.log", view.SelectedRow?.Name);
        Assert.IsFalse(view.IsFiltered);
        Assert.AreEqual("", view.FilterPattern);
        Assert.AreEqual("", view.FilterSummary);
    }

    [TestMethod]
    public void given_filter_changed_when_cleared_then_the_view_from_before_the_first_filter_returns()
    {
        var view = new TreeViewModel(SampleTree());
        var before = Names(view);
        view.SetFilter("a.txt");
        view.SetFilter("d.txt");

        view.SetFilter("  ");

        CollectionAssert.AreEqual(before, Names(view));
    }

    [TestMethod]
    public void given_item_hidden_by_the_filter_when_revealed_then_the_filter_is_cleared()
    {
        var tree = SampleTree();
        var view = new TreeViewModel(tree);
        view.SetFilter("d.txt");
        var hidden = tree.Root.Children!.Single(c => c.Name == "docs").Children!.Single(c => c.Name == "b.log");

        view.Reveal(hidden);

        Assert.IsFalse(view.IsFiltered);
        Assert.AreEqual("b.log", view.SelectedRow?.Name);
    }

    [TestMethod]
    public void given_live_scan_when_records_arrive_then_filter_is_applied_at_most_once_a_second()
    {
        var time = new FakeTimeProvider();
        var view = new TreeViewModel(time);
        var scanner = new Mock<IScanner>();
        IItemSink? sink = null;
        scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink s, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                sink = s;
                return new TaskCompletionSource<ScanOutcome>().Task;
            });
        _ = view.ScanAsync(scanner.Object, new ScanRoot(@"C:\", Volume));
        sink!.Add(Folder(1, 0, @"C:\"));
        sink.Add(File(2, 1, "a.txt", 10));
        sink.Add(File(3, 1, "b.log", 10));
        view.ApplyPendingRecords(TimeSpan.MaxValue);
        view.SetFilter("*.txt");
        CollectionAssert.AreEqual(new[] { @"C:\", "a.txt" }, Names(view));

        sink.Add(File(4, 1, "c.txt", 10));
        view.ApplyPendingRecords(TimeSpan.MaxValue);
        sink.Add(File(5, 1, "d.txt", 10));
        view.ApplyPendingRecords(TimeSpan.MaxValue);

        // The first change after the Filter ran at once (and found c.txt); d.txt waits for the interval.
        CollectionAssert.AreEquivalent(new[] { @"C:\", "a.txt", "c.txt" }, Names(view));
        time.Advance(TimeSpan.FromMilliseconds(999));
        CollectionAssert.AreEquivalent(new[] { @"C:\", "a.txt", "c.txt" }, Names(view));
        time.Advance(TimeSpan.FromMilliseconds(1));
        CollectionAssert.AreEquivalent(new[] { @"C:\", "a.txt", "c.txt", "d.txt" }, Names(view));
        Assert.AreEqual("3 matches, 30 bytes on disk", view.FilterSummary);
    }

    [TestMethod]
    public void given_filtered_tree_when_reapplied_then_selection_and_expanded_folders_are_kept()
    {
        var time = new FakeTimeProvider();
        var tree = SampleTree();
        var view = new TreeViewModel(tree, time);
        view.SetFilter("*.txt");
        view.Collapse(RowNamed(view, "docs"));
        view.SelectedRow = RowNamed(view, "d.txt");
        view.SelectedRows.Add(view.SelectedRow);

        view.RemoveItems([tree.Root.Children!.Single(c => c.Name == "e.txt")]);

        Assert.IsFalse(RowNamed(view, "docs").IsExpanded);
        Assert.IsTrue(RowNamed(view, "pics").IsExpanded);
        Assert.AreEqual("d.txt", view.SelectedRow?.Name);
        Assert.IsFalse(view.Rows.Any(r => r.Name == "e.txt"));
    }

    [TestMethod]
    public void given_filter_when_tree_is_replaced_then_rows_and_summary_follow_the_new_tree_at_once()
    {
        var view = new TreeViewModel(SampleTree());
        view.SetFilter("*.txt");
        view.MarkStale(DateTimeOffset.UtcNow);

        view.ReplaceTree(Build(Folder(1, 0, @"C:\"), Folder(2, 1, "docs"), File(3, 2, "new.txt", 100)));

        CollectionAssert.AreEqual(new[] { @"C:\", "docs", "new.txt" }, Names(view));
        Assert.AreEqual("1 match, 100 bytes on disk", view.FilterSummary);
    }
}
