using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>TreeViewModel.TreeChanged: raised once after each change to the tree, never when nothing changed.</summary>
[TestClass]
[DoNotParallelize]
public sealed class TreeChangedTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly VolumeInfo Volume = new(@"C:\", "System", "NTFS", VolumeKind.Fixed, 1000, 500, "NTFS-1");

    private static ItemRecord Folder(ulong id, ulong parentId, string name) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, id);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size) =>
        new(id, parentId, name, size, size, Modified, ItemFlags.None, id);

    private static ItemTree Build(params ItemRecord[] records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    private static ItemTree SmallTree() => Build(Folder(1, 0, @"C:\"), Folder(2, 1, "Users"), File(3, 2, "notes.txt", 512));


    private static (TreeViewModel ViewModel, Func<int> Raised) Watch(TreeViewModel viewModel)
    {
        var count = 0;
        viewModel.TreeChanged += (_, _) => count++;
        return (viewModel, () => count);
    }

    [TestMethod]
    public void given_records_pending_when_applied_then_tree_changed_once()
    {
        var viewModel = new TreeViewModel();
        var scanner = new Mock<IScanner>();
        IItemSink? sink = null;
        var end = new TaskCompletionSource<ScanOutcome>();
        scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink s, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                sink = s;
                return end.Task;
            });
        _ = viewModel.ScanAsync(scanner.Object, new ScanRoot(@"C:\", Volume));
        var (_, raised) = Watch(viewModel);
        sink!.Add(Folder(1, 0, @"C:\"));
        sink.Add(File(2, 1, "a.txt", 10));

        viewModel.ApplyPendingRecords(TimeSpan.MaxValue);

        Assert.AreEqual(1, raised());
    }

    [TestMethod]
    public void given_nothing_pending_when_applied_then_tree_changed_not_raised()
    {
        var viewModel = new TreeViewModel();
        var end = new TaskCompletionSource<ScanOutcome>();
        var scanner = new Mock<IScanner>();
        scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(end.Task);
        _ = viewModel.ScanAsync(scanner.Object, new ScanRoot(@"C:\", Volume));
        var (_, raised) = Watch(viewModel);

        viewModel.ApplyPendingRecords(TimeSpan.MaxValue);

        Assert.AreEqual(0, raised());
    }

    [TestMethod]
    public void given_finished_tree_when_replaced_then_tree_changed_once()
    {
        var (viewModel, raised) = Watch(new TreeViewModel(SmallTree()));

        viewModel.ReplaceTree(Build(Folder(1, 0, @"C:\"), File(2, 1, "new.bin", 9)));

        Assert.AreEqual(1, raised());
    }

    [TestMethod]
    public void given_catch_up_that_changes_the_tree_when_applied_then_tree_changed_once()
    {
        var (viewModel, raised) = Watch(new TreeViewModel(SmallTree()));
        var created = new FileState(30, true, [(2UL, "new.txt")], 50, 50, Modified, ItemFlags.None);

        var result = viewModel.ApplyCatchUp([created], new HashSet<ulong> { 30 });

        Assert.IsTrue(result.TreeChanged);
        Assert.AreEqual(1, raised());
    }

    [TestMethod]
    public void given_catch_up_that_changes_nothing_when_applied_then_tree_changed_not_raised()
    {
        var (viewModel, raised) = Watch(new TreeViewModel(SmallTree()));

        var result = viewModel.ApplyCatchUp([], null);

        Assert.IsFalse(result.TreeChanged);
        Assert.AreEqual(0, raised());
    }

    private static void UseScanner(TreeViewModel viewModel, ItemRecord[] records, bool completed = true)
    {
        var scanner = new Mock<IScanner>();
        scanner.Setup(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((ScanRoot _, IItemSink sink, IProgress<ScanProgress>? _, CancellationToken _) =>
            {
                foreach (var record in records)
                {
                    sink.Add(record);
                }

                return Task.FromResult(new ScanOutcome(ScanKind.Walk, completed, Journal: null));
            });
        viewModel.RefreshScanFor = path => (scanner.Object, new ScanRoot(path, Volume));
    }

    [TestMethod]
    public async Task given_successful_refresh_when_done_then_tree_changed_once()
    {
        var (viewModel, raised) = Watch(new TreeViewModel(SmallTree()));
        UseScanner(viewModel, [Folder(1, 0, @"C:\Users"), File(2, 1, "notes.txt", 999)]);

        var refreshed = await viewModel.RefreshFolderAsync(@"C:\Users");

        Assert.IsTrue(refreshed);
        Assert.AreEqual(1, raised());
    }

    [TestMethod]
    public async Task given_incomplete_refresh_when_done_then_tree_changed_not_raised()
    {
        var (viewModel, raised) = Watch(new TreeViewModel(SmallTree()));
        UseScanner(viewModel, [Folder(1, 0, @"C:\Users")], completed: false);

        var refreshed = await viewModel.RefreshFolderAsync(@"C:\Users");

        Assert.IsFalse(refreshed);
        Assert.AreEqual(0, raised());
    }

    [TestMethod]
    public void given_items_when_removed_then_tree_changed_once()
    {
        var (viewModel, raised) = Watch(new TreeViewModel(SmallTree()));

        viewModel.RemoveItems([viewModel.Tree!.Root.Children!.First()]);

        Assert.AreEqual(1, raised());
    }

    [TestMethod]
    public void given_no_items_when_removed_then_tree_changed_not_raised()
    {
        var (viewModel, raised) = Watch(new TreeViewModel(SmallTree()));

        viewModel.RemoveItems([]);

        Assert.AreEqual(0, raised());
    }

    [TestMethod]
    public void given_the_root_when_removed_then_tree_changed_not_raised()
    {
        var (viewModel, raised) = Watch(new TreeViewModel(SmallTree()));

        viewModel.RemoveItems([viewModel.Tree!.Root]);

        Assert.AreEqual(0, raised());
    }
}
