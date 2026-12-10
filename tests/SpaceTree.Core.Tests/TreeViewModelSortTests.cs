using System.Globalization;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class TreeViewModelSortTests
{
    private static readonly DateTime Jan = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Feb = new(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Mar = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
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

    private static ItemRecord Folder(ulong id, ulong parentId, string name, DateTime modified) =>
        new(id, parentId, name, 0, 0, modified, ItemFlags.Folder, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name, long sizeOnDisk, long logicalSize, DateTime modified) =>
        new(id, parentId, name, sizeOnDisk, logicalSize, modified, ItemFlags.None, 0);

    /// <summary>
    /// C:\
    ///   big.iso      Size 4000, Logical 4000, Jan
    ///   Photos       Size 3000 (logical 9000), 3 files, 1 folder, Mar
    ///     2025       1 file
    ///       a.jpg    1000 / 7000, Mar
    ///     b.jpg      1000 / 1000, Jan
    ///     c.jpg      1000 / 1000, Jan
    ///   apps         Size 3000, 1 file, Feb
    ///     app.exe    3000 / 3000, Feb
    ///   zero.txt     0, Feb
    /// </summary>
    private static ItemRecord[] Records() =>
    [
        Folder(1, 0, @"C:\", Jan),
        File(2, 1, "big.iso", 4000, 4000, Jan),
        Folder(3, 1, "Photos", Jan),
        Folder(4, 3, "2025", Jan),
        File(5, 4, "a.jpg", 1000, 7000, Mar),
        File(6, 3, "b.jpg", 1000, 1000, Jan),
        File(7, 3, "c.jpg", 1000, 1000, Jan),
        Folder(8, 1, "apps", Jan),
        File(9, 8, "app.exe", 3000, 3000, Feb),
        File(10, 1, "zero.txt", 0, 0, Feb),
    ];

    private static TreeViewModel CreateViewModel()
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in Records())
        {
            builder.Add(record);
        }

        return new TreeViewModel(builder.Build());
    }

    private static string[] Names(TreeViewModel viewModel) => viewModel.Rows.Select(r => r.Name).ToArray();

    private static RowViewModel Row(TreeViewModel viewModel, string name) => viewModel.Rows.Single(r => r.Name == name);

    [TestMethod]
    public void given_new_view_model_when_shown_then_it_sorts_by_size_on_disk_descending_with_ties_by_name()
    {
        var viewModel = CreateViewModel();

        Assert.AreEqual(SortColumn.SizeOnDisk, viewModel.SortColumn);
        Assert.AreEqual(SortDirection.Descending, viewModel.SortDirection);
        CollectionAssert.AreEqual(new[] { @"C:\", "big.iso", "apps", "Photos", "zero.txt" }, Names(viewModel));
    }

    [TestMethod]
    [DataRow(SortColumn.LogicalSize, new[] { "Photos", "big.iso", "apps", "zero.txt" })]
    [DataRow(SortColumn.PercentOfParent, new[] { "big.iso", "apps", "Photos", "zero.txt" })]
    [DataRow(SortColumn.Files, new[] { "Photos", "apps", "big.iso", "zero.txt" })]
    [DataRow(SortColumn.Folders, new[] { "Photos", "apps", "big.iso", "zero.txt" })]
    [DataRow(SortColumn.LastModified, new[] { "Photos", "apps", "zero.txt", "big.iso" })]
    public void given_a_new_column_other_than_name_when_sorted_by_then_it_starts_descending(SortColumn column, string[] expected)
    {
        var viewModel = CreateViewModel();

        viewModel.SortBy(column);

        Assert.AreEqual(column, viewModel.SortColumn);
        Assert.AreEqual(SortDirection.Descending, viewModel.SortDirection);
        CollectionAssert.AreEqual(expected, Names(viewModel)[1..]);
    }

    [TestMethod]
    public void given_name_column_when_sorted_by_then_it_starts_ascending_ignoring_case()
    {
        var viewModel = CreateViewModel();

        viewModel.SortBy(SortColumn.Name);

        Assert.AreEqual(SortDirection.Ascending, viewModel.SortDirection);
        CollectionAssert.AreEqual(new[] { "apps", "big.iso", "Photos", "zero.txt" }, Names(viewModel)[1..]);
    }

    [TestMethod]
    public void given_sorted_column_when_sorted_by_again_then_the_direction_flips()
    {
        var viewModel = CreateViewModel();

        viewModel.SortBy(SortColumn.Name);
        viewModel.SortBy(SortColumn.Name);

        Assert.AreEqual(SortDirection.Descending, viewModel.SortDirection);
        CollectionAssert.AreEqual(new[] { "zero.txt", "Photos", "big.iso", "apps" }, Names(viewModel)[1..]);

        viewModel.SortBy(SortColumn.SizeOnDisk);
        viewModel.SortBy(SortColumn.SizeOnDisk);

        Assert.AreEqual(SortDirection.Ascending, viewModel.SortDirection);
        CollectionAssert.AreEqual(new[] { "zero.txt", "apps", "Photos", "big.iso" }, Names(viewModel)[1..]);
    }

    [TestMethod]
    [DataRow(SortDirection.Descending)]
    [DataRow(SortDirection.Ascending)]
    public void given_equal_values_when_sorted_either_way_then_they_are_ordered_by_name_ascending(SortDirection direction)
    {
        var viewModel = CreateViewModel();
        viewModel.Expand(Row(viewModel, "Photos"));

        viewModel.SortBy(SortColumn.SizeOnDisk);
        if (viewModel.SortDirection != direction)
        {
            viewModel.SortBy(SortColumn.SizeOnDisk);
        }

        // "apps" and "Photos" are both 3000; 2025, b.jpg and c.jpg are all 1000.
        var expected = direction == SortDirection.Descending
            ? new[] { @"C:\", "big.iso", "apps", "Photos", "2025", "b.jpg", "c.jpg", "zero.txt" }
            : new[] { @"C:\", "zero.txt", "apps", "Photos", "2025", "b.jpg", "c.jpg", "big.iso" };
        CollectionAssert.AreEqual(expected, Names(viewModel));
    }

    [TestMethod]
    public void given_expanded_rows_when_re_sorted_then_the_same_rows_stay_expanded_with_their_children_sorted_below()
    {
        var viewModel = CreateViewModel();
        viewModel.Expand(Row(viewModel, "Photos"));
        viewModel.Expand(Row(viewModel, "2025"));
        viewModel.Expand(Row(viewModel, "apps"));
        viewModel.Collapse(Row(viewModel, "apps"));
        var photos = Row(viewModel, "Photos");

        viewModel.SortBy(SortColumn.Name);

        CollectionAssert.AreEqual(
            new[] { @"C:\", "apps", "big.iso", "Photos", "2025", "a.jpg", "b.jpg", "c.jpg", "zero.txt" },
            Names(viewModel));
        CollectionAssert.AreEquivalent(new[] { @"C:\", "Photos", "2025" }, viewModel.Rows.Where(r => r.IsExpanded).Select(r => r.Name).ToArray());
        Assert.AreSame(photos, Row(viewModel, "Photos"), "re-sorting keeps the row objects, so selection survives");
        Assert.AreEqual(3, Row(viewModel, "a.jpg").Level);
    }

    [TestMethod]
    public void given_non_default_sort_when_a_row_is_expanded_then_its_children_are_in_that_order()
    {
        var viewModel = CreateViewModel();
        viewModel.SortBy(SortColumn.Name);

        viewModel.Expand(Row(viewModel, "Photos"));

        CollectionAssert.AreEqual(
            new[] { @"C:\", "apps", "big.iso", "Photos", "2025", "b.jpg", "c.jpg", "zero.txt" },
            Names(viewModel));
    }

    [TestMethod]
    public void given_sort_changes_when_sorted_by_then_sort_column_and_direction_are_notified()
    {
        var viewModel = CreateViewModel();
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        viewModel.SortBy(SortColumn.Files);

        CollectionAssert.Contains(changed, nameof(TreeViewModel.SortColumn));
    }

    [TestMethod]
    public void given_cloud_only_file_of_5_gb_with_nothing_on_disk_when_sorted_by_size_on_disk_then_it_ranks_by_its_size_on_disk()
    {
        const long fiveGb = 5L * 1024 * 1024 * 1024;
        var builder = new ItemTreeBuilder();
        builder.Add(Folder(1, 0, @"C:\", Jan));
        builder.Add(new ItemRecord(2, 1, "cloud.mkv", 0, fiveGb, Jan, ItemFlags.CloudOnly, 0));
        builder.Add(File(3, 1, "local.txt", 4096, 4096, Jan));
        var viewModel = new TreeViewModel(builder.Build());

        CollectionAssert.AreEqual(new[] { @"C:\", "local.txt", "cloud.mkv" }, Names(viewModel));

        viewModel.SortBy(SortColumn.LogicalSize);

        CollectionAssert.AreEqual(new[] { @"C:\", "cloud.mkv", "local.txt" }, Names(viewModel));
    }

    [TestMethod]
    public void given_non_default_sort_when_records_arrive_mid_scan_then_new_rows_follow_the_chosen_order()
    {
        var scanner = new ManualScanner();
        var viewModel = new TreeViewModel();
        _ = viewModel.ScanAsync(scanner, Root);
        scanner.Add(Folder(1, 0, @"C:\", Jan), File(2, 1, "b.txt", 10, 10, Jan));
        viewModel.ApplyPendingRecords(TimeSpan.MaxValue);
        viewModel.SortBy(SortColumn.Name);

        scanner.Add(File(3, 1, "a.txt", 1, 1, Jan), File(4, 1, "c.txt", 100, 100, Jan));
        viewModel.ApplyPendingRecords(TimeSpan.MaxValue);

        CollectionAssert.AreEqual(new[] { @"C:\", "a.txt", "b.txt", "c.txt" }, Names(viewModel));
    }

    [TestMethod]
    public void given_files_arriving_mid_scan_when_applied_then_counts_dates_and_sibling_percentages_are_notified()
    {
        var scanner = new ManualScanner();
        var viewModel = new TreeViewModel();
        _ = viewModel.ScanAsync(scanner, Root);
        scanner.Add(Folder(1, 0, @"C:\", Jan), Folder(2, 1, "Users", Jan), File(3, 1, "page.sys", 100, 100, Jan));
        viewModel.ApplyPendingRecords(TimeSpan.MaxValue);
        var root = viewModel.Rows[0];
        var page = Row(viewModel, "page.sys");
        var rootChanges = new List<string?>();
        var pageChanges = new List<string?>();
        root.PropertyChanged += (_, e) => rootChanges.Add(e.PropertyName);
        page.PropertyChanged += (_, e) => pageChanges.Add(e.PropertyName);

        scanner.Add(File(4, 2, "new.txt", 100, 100, Mar));
        viewModel.ApplyPendingRecords(TimeSpan.MaxValue);

        foreach (var property in new[]
                 {
                     nameof(RowViewModel.FilesText), nameof(RowViewModel.FoldersText), nameof(RowViewModel.LastModifiedText),
                     nameof(RowViewModel.LogicalSizeText), nameof(RowViewModel.SizeOnDiskText),
                 })
        {
            CollectionAssert.Contains(rootChanges, property);
        }

        CollectionAssert.Contains(pageChanges, nameof(RowViewModel.PercentOfParent));
        CollectionAssert.Contains(pageChanges, nameof(RowViewModel.PercentOfParentText));
        Assert.AreEqual("50.0 %", page.PercentOfParentText);
        Assert.AreEqual("2", root.FilesText);
    }

    private sealed class ManualScanner : IScanner
    {
        private readonly TaskCompletionSource<ScanOutcome> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private IItemSink? _sink;

        public Task<ScanOutcome> ScanAsync(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
        {
            _sink = sink;
            return _outcome.Task;
        }

        public void Add(params ItemRecord[] records)
        {
            foreach (var record in records)
            {
                _sink!.Add(record);
            }
        }
    }
}
