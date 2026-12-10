using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>Recycle: confirm, move to the Recycle Bin, update the tree without a rescan, summarise failures.</summary>
[TestClass]
public sealed class RecycleTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong id, ulong parentId, string name) => new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size) => new(id, parentId, name, size, size, Modified, ItemFlags.None, 0);

    private static readonly ItemRecord[] Layout =
    [
        Folder(1, 0, @"C:\"),
        Folder(2, 1, "Users"),
        File(3, 2, "a.bin", 1000),
        File(4, 2, "b.bin", 300),
        File(5, 1, "pagefile.sys", 50),
    ];

    private readonly Mock<IShellOperations> _shell = new();
    private readonly Mock<IUserPrompts> _prompts = new();

    private static ItemTree Build(IEnumerable<ItemRecord> records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    private (TreeViewModel View, RecycleWorkflow Workflow) Create()
    {
        var view = new TreeViewModel(Build(Layout));
        return (view, new RecycleWorkflow(view, _shell.Object, _prompts.Object));
    }

    private static Item ItemAt(TreeViewModel view, string path) =>
        Flatten(view.Tree!.Root).Single(i => i.FullPath == path);

    private static IEnumerable<Item> Flatten(Item item) =>
        new[] { item }.Concat((item.Children ?? []).SelectMany(Flatten));

    private void ShellReturns(params RecycleResult[] results) =>
        _shell.Setup(s => s.RecycleAsync(It.IsAny<IReadOnlyList<string>>())).ReturnsAsync(results);

    [TestMethod]
    public async Task given_user_cancels_when_recycling_then_shell_is_never_called_and_tree_is_unchanged()
    {
        var (view, workflow) = Create();
        _prompts.Setup(p => p.ConfirmRecycle(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>())).Returns(false);

        await workflow.RunAsync([ItemAt(view, @"C:\Users\a.bin")]);

        _shell.Verify(s => s.RecycleAsync(It.IsAny<IReadOnlyList<string>>()), Times.Never);
        Assert.AreEqual(1350, view.Tree!.Root.SizeOnDisk);
    }

    [TestMethod]
    public async Task given_folder_and_a_file_inside_it_when_confirming_then_inner_file_is_dropped_and_total_counts_once()
    {
        var (view, workflow) = Create();
        IReadOnlyList<string>? askedPaths = null;
        long askedTotal = 0;
        _prompts.Setup(p => p.ConfirmRecycle(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>()))
            .Callback((IReadOnlyList<string> paths, long total) => (askedPaths, askedTotal) = (paths, total))
            .Returns(false);

        await workflow.RunAsync([ItemAt(view, @"C:\Users"), ItemAt(view, @"C:\Users\a.bin"), ItemAt(view, @"C:\pagefile.sys")]);

        CollectionAssert.AreEquivalent(new[] { @"C:\Users", @"C:\pagefile.sys" }, askedPaths!.ToArray());
        Assert.AreEqual(1350, askedTotal);
    }

    [TestMethod]
    public async Task given_mixed_results_when_recycled_then_only_recycled_items_leave_the_tree_and_totals_match_a_fresh_build()
    {
        var (view, workflow) = Create();
        _prompts.Setup(p => p.ConfirmRecycle(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>())).Returns(true);
        ShellReturns(
            new RecycleResult(@"C:\Users\a.bin", RecycleOutcome.Recycled, null),
            new RecycleResult(@"C:\Users\b.bin", RecycleOutcome.Refused, "too big for the Recycle Bin"),
            new RecycleResult(@"C:\pagefile.sys", RecycleOutcome.Failed, "the file is open in another program"));
        string? summary = null;
        _prompts.Setup(p => p.ShowRecycleSummary(It.IsAny<string>(), It.IsAny<int>())).Callback((string s, int _) => summary = s);

        await workflow.RunAsync([ItemAt(view, @"C:\Users\a.bin"), ItemAt(view, @"C:\Users\b.bin"), ItemAt(view, @"C:\pagefile.sys")]);

        var expected = Build(Layout.Where(r => r.Name != "a.bin"));
        Assert.AreEqual(expected.Root.SizeOnDisk, view.Tree!.Root.SizeOnDisk);
        Assert.AreEqual(expected.Root.Files, view.Tree.Root.Files);
        Assert.IsFalse(Flatten(view.Tree.Root).Any(i => i.Name == "a.bin"));
        Assert.IsFalse(view.Rows.Any(r => r.Item.Name == "a.bin"));
        StringAssert.Contains(summary, "1 Item recycled.");
        StringAssert.Contains(summary, @"C:\Users\b.bin: too big for the Recycle Bin");
        StringAssert.Contains(summary, @"C:\pagefile.sys: the file is open in another program");
    }

    [TestMethod]
    public async Task given_paths_that_differ_only_by_case_when_recycling_then_it_does_not_throw_and_asks_the_shell_once()
    {
        var view = new TreeViewModel(Build([.. Layout, File(6, 2, "A.BIN", 7)]));
        var workflow = new RecycleWorkflow(view, _shell.Object, _prompts.Object);
        _prompts.Setup(p => p.ConfirmRecycle(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>())).Returns(true);
        IReadOnlyList<string>? sent = null;
        _shell.Setup(s => s.RecycleAsync(It.IsAny<IReadOnlyList<string>>()))
            .Callback((IReadOnlyList<string> paths) => sent = paths)
            .ReturnsAsync((IReadOnlyList<string> paths) => paths.Select(p => new RecycleResult(p, RecycleOutcome.Recycled, null)).ToList());

        await workflow.RunAsync([ItemAt(view, @"C:\Users\a.bin"), ItemAt(view, @"C:\Users\A.BIN")]);

        Assert.HasCount(1, sent!);
        Assert.AreEqual(300, view.Tree!.Root.Children!.Single(c => c.Name == "Users").SizeOnDisk);
    }

    [TestMethod]
    public async Task given_everything_recycled_when_done_then_no_summary_is_shown()
    {
        var (view, workflow) = Create();
        _prompts.Setup(p => p.ConfirmRecycle(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>())).Returns(true);
        ShellReturns(new RecycleResult(@"C:\pagefile.sys", RecycleOutcome.Recycled, null));

        await workflow.RunAsync([ItemAt(view, @"C:\pagefile.sys")]);

        _prompts.Verify(p => p.ShowRecycleSummary(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        Assert.AreEqual(1300, view.Tree!.Root.SizeOnDisk);
    }

    [TestMethod]
    public async Task given_scan_root_selected_when_recycling_then_it_is_ignored()
    {
        var (view, workflow) = Create();

        await workflow.RunAsync([view.Tree!.Root]);

        _prompts.Verify(p => p.ConfirmRecycle(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>()), Times.Never);
    }

    [TestMethod]
    public void given_menu_with_a_recycle_workflow_when_shown_then_recycle_is_enabled()
    {
        var (view, workflow) = Create();

        var menu = new ContextMenuViewModel(view, Mock.Of<IClipboard>(), workflow);

        Assert.IsTrue(menu.RecycleCommand.CanExecute(null));
    }
}
