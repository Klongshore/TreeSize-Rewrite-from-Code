using System.Globalization;
using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>Multi-select, the app's own right-click menu (Refresh, Copy path, Recycle…) and Refresh of one folder.</summary>
[TestClass]
[DoNotParallelize]
public sealed class RefreshTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly VolumeInfo Volume = new(@"C:\", "System", "NTFS", VolumeKind.Fixed, 1000, 500, "NTFS-1");
    private CultureInfo _originalCulture = CultureInfo.CurrentCulture;

    /// <summary>The paths the fake scanner was asked to Walk Scan.</summary>
    private readonly List<string> _scannedPaths = [];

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

    /// <summary>
    /// C:\ (3584)
    ///   Users (2560)
    ///     Ann (2048)
    ///       Videos (2048)
    ///         video.mp4 2048
    ///     notes.txt 512
    ///   pagefile.sys 1024
    /// </summary>
    private static TreeViewModel CreateViewModel()
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in new[]
                 {
                     Folder(1, 0, @"C:\"),
                     Folder(2, 1, "Users"),
                     Folder(3, 2, "Ann"),
                     Folder(4, 3, "Videos"),
                     File(5, 4, "video.mp4", 2048),
                     File(6, 2, "notes.txt", 512),
                     File(7, 1, "pagefile.sys", 1024),
                 })
        {
            builder.Add(record);
        }

        return new TreeViewModel(builder.Build());
    }

    /// <summary>Lets Refresh Walk Scan with a scanner that reports <paramref name="records"/> and the given outcome.</summary>
    private void UseScanner(TreeViewModel viewModel, ItemRecord[] records, bool completed = true)
    {
        var scanner = new Mock<IScanner>();
        scanner
            .Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot root, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                _scannedPaths.Add(root.Path);
                foreach (var record in records)
                {
                    sink.Add(record);
                }

                return Task.FromResult(new ScanOutcome(ScanKind.Walk, completed, Journal: null));
            });
        viewModel.RefreshScanFor = path => (scanner.Object, new ScanRoot(path, Volume));
    }

    /// <summary>A Walk Scan of Users after a download arrived in Ann's Videos.</summary>
    private static readonly ItemRecord[] UsersAfterDownload =
    [
        Folder(1, 0, @"C:\Users"),
        Folder(2, 1, "Ann"),
        Folder(3, 2, "Videos"),
        File(4, 3, "video.mp4", 2048),
        File(5, 3, "download.iso", 4096),
        File(6, 1, "notes.txt", 512),
    ];

    private static string[] Names(TreeViewModel viewModel) => viewModel.Rows.Select(r => r.Name).ToArray();

    private static RowViewModel Row(TreeViewModel viewModel, string name) => viewModel.Rows.Single(r => r.Name == name);

    [TestMethod]
    public void given_expanded_folders_below_when_folder_refreshed_then_they_stay_expanded_and_show_the_new_item()
    {
        var viewModel = CreateViewModel();
        viewModel.Expand(Row(viewModel, "Users"));
        viewModel.Expand(Row(viewModel, "Ann"));
        viewModel.Expand(Row(viewModel, "Videos"));
        UseScanner(viewModel, UsersAfterDownload);

        var refreshed = viewModel.RefreshFolderAsync(@"C:\Users").GetAwaiter().GetResult();

        Assert.IsTrue(refreshed);
        CollectionAssert.AreEqual(
            new[] { @"C:\", "Users", "Ann", "Videos", "download.iso", "video.mp4", "notes.txt", "pagefile.sys" },
            Names(viewModel));
        Assert.IsTrue(Row(viewModel, "Videos").IsExpanded);
        Assert.AreEqual(4096L + 2048 + 512 + 1024, viewModel.Rows[0].SizeOnDisk);
        CollectionAssert.AreEqual(new[] { @"C:\Users" }, _scannedPaths);
    }

    [TestMethod]
    public void given_file_path_when_refreshed_then_its_parent_folder_is_walk_scanned()
    {
        var viewModel = CreateViewModel();
        UseScanner(viewModel, UsersAfterDownload);

        var refreshed = viewModel.RefreshFolderAsync(@"C:\Users\notes.txt").GetAwaiter().GetResult();

        Assert.IsTrue(refreshed);
        CollectionAssert.AreEqual(new[] { @"C:\Users" }, _scannedPaths);
    }

    [TestMethod]
    public void given_refresh_running_when_scanning_then_the_folders_row_is_refreshing_until_it_ends()
    {
        var viewModel = CreateViewModel();
        var outcome = new TaskCompletionSource<ScanOutcome>();
        var scanner = new Mock<IScanner>();
        scanner
            .Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                sink.Add(Folder(1, 0, @"C:\Users"));
                return outcome.Task;
            });
        viewModel.RefreshScanFor = path => (scanner.Object, new ScanRoot(path, Volume));

        var refresh = viewModel.RefreshFolderAsync(@"C:\Users");

        Assert.IsTrue(Row(viewModel, "Users").IsRefreshing);
        Assert.IsFalse(Row(viewModel, @"C:\").IsRefreshing);
        outcome.SetResult(new ScanOutcome(ScanKind.Walk, Completed: true, Journal: null));
        Assert.IsTrue(refresh.GetAwaiter().GetResult());
        Assert.IsFalse(Row(viewModel, "Users").IsRefreshing);
    }

    [TestMethod]
    public void given_refresh_running_when_a_row_for_the_folder_is_created_then_it_is_refreshing_too()
    {
        var viewModel = CreateViewModel();
        var outcome = new TaskCompletionSource<ScanOutcome>();
        var scanner = new Mock<IScanner>();
        scanner
            .Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(outcome.Task);
        viewModel.RefreshScanFor = path => (scanner.Object, new ScanRoot(path, Volume));

        var refresh = viewModel.RefreshFolderAsync(@"C:\Users\Ann");
        viewModel.Expand(Row(viewModel, "Users"));

        Assert.IsTrue(Row(viewModel, "Ann").IsRefreshing);
        outcome.SetResult(new ScanOutcome(ScanKind.Walk, Completed: false, Journal: null));
        refresh.GetAwaiter().GetResult();
        Assert.IsFalse(Row(viewModel, "Ann").IsRefreshing);
    }

    [TestMethod]
    public void given_scan_not_completed_when_refreshed_then_the_tree_is_unchanged()
    {
        var viewModel = CreateViewModel();
        var tree = viewModel.Tree!;
        UseScanner(viewModel, [Folder(1, 0, @"C:\Users")], completed: false);

        var refreshed = viewModel.RefreshFolderAsync(@"C:\Users").GetAwaiter().GetResult();

        Assert.IsFalse(refreshed);
        Assert.AreEqual(3584L, tree.Root.SizeOnDisk);
        Assert.AreEqual(2, tree.Root.Children!.Single(c => c.Name == "Users").Children!.Count);
    }

    [TestMethod]
    public void given_scanner_fails_when_refreshed_then_the_tree_is_unchanged_and_nothing_is_refreshing()
    {
        var viewModel = CreateViewModel();
        var scanner = new Mock<IScanner>();
        scanner
            .Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("The device is not ready."));
        viewModel.RefreshScanFor = path => (scanner.Object, new ScanRoot(path, Volume));

        var refreshed = viewModel.RefreshFolderAsync(@"C:\Users").GetAwaiter().GetResult();

        Assert.IsFalse(refreshed);
        Assert.AreEqual(3584L, viewModel.Tree!.Root.SizeOnDisk);
        Assert.IsFalse(Row(viewModel, "Users").IsRefreshing);
    }

    [TestMethod]
    public void given_path_not_in_the_tree_when_refreshed_then_nothing_is_scanned()
    {
        var viewModel = CreateViewModel();
        UseScanner(viewModel, UsersAfterDownload);

        Assert.IsFalse(viewModel.RefreshFolderAsync(@"C:\Nowhere").GetAwaiter().GetResult());
        Assert.IsFalse(viewModel.RefreshFolderAsync(@"D:\Users").GetAwaiter().GetResult());
        Assert.AreEqual(0, _scannedPaths.Count);
    }

    [TestMethod]
    public void given_path_in_other_case_when_refreshed_then_the_folder_is_found()
    {
        var viewModel = CreateViewModel();
        UseScanner(viewModel, UsersAfterDownload);

        Assert.IsTrue(viewModel.RefreshFolderAsync(@"c:\users").GetAwaiter().GetResult());
        CollectionAssert.AreEqual(new[] { @"C:\Users" }, _scannedPaths);
    }

    [TestMethod]
    public void given_live_scan_running_when_refreshed_then_nothing_is_scanned()
    {
        var viewModel = new TreeViewModel();
        var scanner = new Mock<IScanner>();
        scanner
            .Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                sink.Add(Folder(1, 0, @"C:\"));
                sink.Add(Folder(2, 1, "Users"));
                return new TaskCompletionSource<ScanOutcome>().Task;
            });
        _ = viewModel.ScanAsync(scanner.Object, new ScanRoot(@"C:\", Volume));
        viewModel.ApplyPendingRecords(TimeSpan.FromSeconds(1));
        UseScanner(viewModel, UsersAfterDownload);

        Assert.IsFalse(viewModel.RefreshFolderAsync(@"C:\Users").GetAwaiter().GetResult());
        Assert.AreEqual(0, _scannedPaths.Count);
    }

    [TestMethod]
    public void given_selected_rows_when_refreshed_then_the_same_paths_are_selected()
    {
        var viewModel = CreateViewModel();
        viewModel.Expand(Row(viewModel, "Users"));
        viewModel.SelectedRow = Row(viewModel, "notes.txt");
        viewModel.SelectedRows.Add(Row(viewModel, "notes.txt"));
        viewModel.SelectedRows.Add(Row(viewModel, "pagefile.sys"));
        UseScanner(viewModel, UsersAfterDownload);

        viewModel.RefreshFolderAsync(@"C:\Users").GetAwaiter().GetResult();

        Assert.AreSame(Row(viewModel, "notes.txt"), viewModel.SelectedRow);
        CollectionAssert.AreEquivalent(
            new[] { Row(viewModel, "notes.txt"), Row(viewModel, "pagefile.sys") },
            viewModel.SelectedRows.ToArray());
    }

    [TestMethod]
    public void given_several_rows_selected_when_copy_path_then_their_full_paths_go_on_the_clipboard_one_per_line()
    {
        var viewModel = CreateViewModel();
        viewModel.Expand(Row(viewModel, "Users"));
        var clipboard = new Mock<IClipboard>();
        var menu = new ContextMenuViewModel(viewModel, clipboard.Object);

        // Selected bottom-up: the paths still come in display order.
        viewModel.SelectedRows.Add(Row(viewModel, "pagefile.sys"));
        viewModel.SelectedRows.Add(Row(viewModel, "notes.txt"));
        menu.CopyPathCommand.Execute(null);

        clipboard.Verify(c => c.SetText("C:\\Users\\notes.txt\r\nC:\\pagefile.sys"), Times.Once);
    }

    [TestMethod]
    public void given_nothing_selected_when_copy_path_then_the_clipboard_is_left_alone()
    {
        var viewModel = CreateViewModel();
        var clipboard = new Mock<IClipboard>();
        var menu = new ContextMenuViewModel(viewModel, clipboard.Object);

        menu.CopyPathCommand.Execute(null);

        clipboard.Verify(c => c.SetText(It.IsAny<string>()), Times.Never);
    }

    [TestMethod]
    public void given_menu_opened_on_a_file_when_refresh_then_its_parent_folder_is_refreshed()
    {
        var viewModel = CreateViewModel();
        viewModel.Expand(Row(viewModel, "Users"));
        UseScanner(viewModel, UsersAfterDownload);
        var menu = new ContextMenuViewModel(viewModel, Mock.Of<IClipboard>()) { Target = Row(viewModel, "notes.txt") };

        menu.RefreshCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        CollectionAssert.AreEqual(new[] { @"C:\Users" }, _scannedPaths);
        Assert.AreEqual(4096L + 2048 + 512 + 1024, viewModel.Rows[0].SizeOnDisk);
    }

    [TestMethod]
    public void given_menu_when_shown_then_recycle_is_there_but_disabled()
    {
        var menu = new ContextMenuViewModel(CreateViewModel(), Mock.Of<IClipboard>());

        Assert.IsFalse(menu.RecycleCommand.CanExecute(null));
    }

    [TestMethod]
    public void given_refresh_running_when_refreshes_are_cancelled_then_its_scan_is_cancelled_and_the_tree_is_unchanged()
    {
        var viewModel = CreateViewModel();
        var token = CancellationToken.None;
        var outcome = new TaskCompletionSource<ScanOutcome>();
        var scanner = new Mock<IScanner>();
        scanner
            .Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken ct) =>
            {
                token = ct;
                sink.Add(Folder(1, 0, @"C:\Users"));
                return outcome.Task;
            });
        viewModel.RefreshScanFor = path => (scanner.Object, new ScanRoot(path, Volume));

        var refresh = viewModel.RefreshFolderAsync(@"C:\Users");
        viewModel.CancelRefreshes();

        Assert.IsTrue(token.IsCancellationRequested);
        outcome.SetResult(new ScanOutcome(ScanKind.Walk, Completed: true, Journal: null));
        Assert.IsFalse(refresh.GetAwaiter().GetResult());
        Assert.AreEqual(3584L, viewModel.Tree!.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_scanner_reports_bad_records_when_refreshed_then_the_tree_is_unchanged()
    {
        var viewModel = CreateViewModel();
        UseScanner(viewModel, [File(2, 1, "orphan", 5)]);

        Assert.IsFalse(viewModel.RefreshFolderAsync(@"C:\Users").GetAwaiter().GetResult());
        Assert.AreEqual(3584L, viewModel.Tree!.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_one_refresh_running_when_another_folder_is_refreshed_from_the_menu_then_it_can_run_too()
    {
        var viewModel = CreateViewModel();
        var scanner = new Mock<IScanner>();
        scanner
            .Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(new TaskCompletionSource<ScanOutcome>().Task);
        viewModel.RefreshScanFor = path => (scanner.Object, new ScanRoot(path, Volume));
        var menu = new ContextMenuViewModel(viewModel, Mock.Of<IClipboard>()) { Target = Row(viewModel, "Users") };

        _ = menu.RefreshCommand.ExecuteAsync(null);

        Assert.IsTrue(menu.RefreshCommand.CanExecute(null));
    }

    [TestMethod]
    public void given_refresh_that_succeeds_when_done_then_folder_refreshed_is_raised_and_nothing_failed()
    {
        var viewModel = CreateViewModel();
        UseScanner(viewModel, UsersAfterDownload);
        var refreshedCount = 0;
        var failures = new List<string>();
        viewModel.FolderRefreshed += (_, _) => refreshedCount++;
        viewModel.RefreshFailed += (_, message) => failures.Add(message);

        viewModel.RefreshFolderAsync(@"C:\Users").GetAwaiter().GetResult();

        Assert.AreEqual(1, refreshedCount);
        Assert.IsEmpty(failures);
    }

    [TestMethod]
    public void given_refresh_scan_that_does_not_complete_when_done_then_refresh_failed_says_so_and_tree_is_unchanged()
    {
        var viewModel = CreateViewModel();
        UseScanner(viewModel, UsersAfterDownload, completed: false);
        var failures = new List<string>();
        viewModel.RefreshFailed += (_, message) => failures.Add(message);

        var refreshed = viewModel.RefreshFolderAsync(@"C:\Users").GetAwaiter().GetResult();

        Assert.IsFalse(refreshed);
        Assert.HasCount(1, failures);
        StringAssert.Contains(failures[0], @"C:\Users");
        Assert.AreEqual(3584, viewModel.Tree!.Root.SizeOnDisk);
    }

    [TestMethod]
    public void given_refresh_scan_that_throws_when_done_then_refresh_failed_carries_the_reason()
    {
        var viewModel = CreateViewModel();
        var scanner = new Mock<IScanner>();
        scanner
            .Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Throws(new IOException("The device is not ready."));
        viewModel.RefreshScanFor = path => (scanner.Object, new ScanRoot(path, Volume));
        var failures = new List<string>();
        viewModel.RefreshFailed += (_, message) => failures.Add(message);

        viewModel.RefreshFolderAsync(@"C:\Users").GetAwaiter().GetResult();

        Assert.HasCount(1, failures);
        StringAssert.Contains(failures[0], "The device is not ready.");
    }

    [TestMethod]
    public async Task given_catch_up_changed_the_tree_while_a_refresh_scanned_when_it_finishes_then_the_older_result_is_dropped()
    {
        ItemRecord Node(ulong id, ulong parent, string name, bool folder, long size = 0) =>
            new(id, parent, name, size, size, Modified, folder ? ItemFlags.Folder : ItemFlags.None, id);
        var builder = new ItemTreeBuilder();
        foreach (var record in new[] { Node(5, 0, @"C:\", true), Node(10, 5, "Users", true), Node(20, 10, "old.txt", false, 100) })
        {
            builder.Add(record);
        }

        var viewModel = new TreeViewModel(builder.Build());
        var release = new TaskCompletionSource();
        var scanner = new Mock<IScanner>();
        scanner
            .Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(async (ScanRoot _, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                await release.Task;
                sink.Add(new ItemRecord(1, 0, @"C:\Users", 0, 0, Modified, ItemFlags.Folder, 10));
                sink.Add(new ItemRecord(2, 1, "old.txt", 100, 100, Modified, ItemFlags.None, 20));
                return new ScanOutcome(ScanKind.Walk, true, null);
            });
        viewModel.RefreshScanFor = path => (scanner.Object, new ScanRoot(path, Volume));
        var failures = new List<string>();
        viewModel.RefreshFailed += (_, message) => failures.Add(message);

        var refreshing = viewModel.RefreshFolderAsync(@"C:\Users");
        var created = new FileState(30, true, [(10UL, "new.txt")], 50, 50, Modified, ItemFlags.None);
        var result = viewModel.ApplyCatchUp([created], new HashSet<ulong> { 30 });
        release.SetResult();
        var refreshed = await refreshing;

        Assert.IsTrue(result.TreeChanged);
        Assert.IsFalse(refreshed);
        Assert.HasCount(1, failures);
        Assert.AreEqual(150, viewModel.Tree!.Root.SizeOnDisk);
    }
}
