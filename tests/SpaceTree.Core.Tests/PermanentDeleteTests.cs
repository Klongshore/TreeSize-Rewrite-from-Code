using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>Permanent Delete: confirm, delete, update the tree without a rescan, refuse protected Items, summarise.</summary>
[TestClass]
public sealed class PermanentDeleteTests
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

    private (TreeViewModel View, PermanentDeleteWorkflow Workflow) Create()
    {
        var view = new TreeViewModel(Build(Layout));
        return (view, new PermanentDeleteWorkflow(view, _shell.Object, _prompts.Object));
    }

    private static Item ItemAt(TreeViewModel view, string path) => Flatten(view.Tree!.Root).Single(i => i.FullPath == path);

    private static IEnumerable<Item> Flatten(Item item) => new[] { item }.Concat((item.Children ?? []).SelectMany(Flatten));

    private void ShellReturns(params RecycleResult[] results) =>
        _shell.Setup(s => s.DeletePermanentlyAsync(It.IsAny<IReadOnlyList<string>>())).ReturnsAsync(results);

    private void UserConfirms(bool answer) =>
        _prompts.Setup(p => p.ConfirmPermanentDelete(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>())).Returns(answer);

    [TestMethod]
    public async Task given_user_cancels_when_deleting_then_shell_is_never_called_and_tree_is_unchanged()
    {
        var (view, workflow) = Create();
        UserConfirms(false);

        await workflow.RunAsync([ItemAt(view, @"C:\Users\a.bin")]);

        _shell.Verify(s => s.DeletePermanentlyAsync(It.IsAny<IReadOnlyList<string>>()), Times.Never);
        Assert.AreEqual(1350, view.Tree!.Root.SizeOnDisk);
    }

    [TestMethod]
    public async Task given_the_scan_root_selected_with_a_folder_when_deleting_then_only_the_folder_is_asked_about()
    {
        var (view, workflow) = Create();
        UserConfirms(false);

        await workflow.RunAsync([view.Tree!.Root, ItemAt(view, @"C:\Users")]);

        _prompts.Verify(p => p.ConfirmPermanentDelete(It.Is<IReadOnlyList<string>>(l => l.SequenceEqual(new[] { @"C:\Users" })), 1300), Times.Once);
    }

    [TestMethod]
    public async Task given_only_the_scan_root_when_deleting_then_it_is_refused_without_asking()
    {
        var (view, workflow) = Create();
        string? summary = null;
        _prompts.Setup(p => p.ShowSummary(It.IsAny<string>())).Callback((string s) => summary = s);

        var results = await workflow.RunAsync([view.Tree!.Root]);

        _prompts.Verify(p => p.ConfirmPermanentDelete(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>()), Times.Never);
        _shell.Verify(s => s.DeletePermanentlyAsync(It.IsAny<IReadOnlyList<string>>()), Times.Never);
        Assert.AreEqual(RecycleOutcome.Refused, results.Single().Outcome);
        StringAssert.Contains(summary, "can't permanently delete the Scan Root or a drive root");
    }

    [TestMethod]
    public async Task given_mixed_results_when_deleting_then_only_deleted_items_leave_the_tree_and_totals_match_a_fresh_build()
    {
        var (view, workflow) = Create();
        UserConfirms(true);
        ShellReturns(
            new RecycleResult(@"C:\Users\a.bin", RecycleOutcome.Deleted, null),
            new RecycleResult(@"C:\Users\b.bin", RecycleOutcome.Failed, "the file is open in another program"),
            new RecycleResult(@"C:\pagefile.sys", RecycleOutcome.Deleted, null));
        string? summary = null;
        _prompts.Setup(p => p.ShowSummary(It.IsAny<string>())).Callback((string s) => summary = s);

        await workflow.RunAsync([ItemAt(view, @"C:\Users\a.bin"), ItemAt(view, @"C:\Users\b.bin"), ItemAt(view, @"C:\pagefile.sys")]);

        var fresh = Build([Folder(1, 0, @"C:\"), Folder(2, 1, "Users"), File(4, 2, "b.bin", 300)]);
        Assert.AreEqual(fresh.Root.SizeOnDisk, view.Tree!.Root.SizeOnDisk);
        StringAssert.Contains(summary, "2 Items deleted");
        StringAssert.Contains(summary, "1 Item failed");
        StringAssert.Contains(summary, "the file is open in another program");
    }

    [TestMethod]
    public async Task given_everything_deleted_when_deleting_then_no_summary_is_shown()
    {
        var (view, workflow) = Create();
        UserConfirms(true);
        ShellReturns(new RecycleResult(@"C:\pagefile.sys", RecycleOutcome.Deleted, null));

        await workflow.RunAsync([ItemAt(view, @"C:\pagefile.sys")]);

        _prompts.Verify(p => p.ShowSummary(It.IsAny<string>()), Times.Never);
        Assert.AreEqual(1300, view.Tree!.Root.SizeOnDisk);
    }

    [TestMethod]
    public async Task given_paths_in_other_case_when_running_on_paths_then_the_matching_items_are_deleted()
    {
        var (view, workflow) = Create();
        UserConfirms(false);

        await workflow.RunOnPathsAsync([@"c:\USERS\A.bin"]);

        _prompts.Verify(p => p.ConfirmPermanentDelete(It.Is<IReadOnlyList<string>>(l => l.SequenceEqual(new[] { @"C:\Users\a.bin" })), 1000), Times.Once);
    }

    [TestMethod]
    public async Task given_recycle_refused_items_when_user_chooses_delete_permanently_then_exactly_the_refused_paths_are_deleted()
    {
        var view = new TreeViewModel(Build(Layout));
        var permanent = new PermanentDeleteWorkflow(view, _shell.Object, _prompts.Object);
        var recycle = new RecycleWorkflow(view, _shell.Object, _prompts.Object, permanent);
        _prompts.Setup(p => p.ConfirmRecycle(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>())).Returns(true);
        _shell.Setup(s => s.RecycleAsync(It.IsAny<IReadOnlyList<string>>())).ReturnsAsync(new[]
        {
            new RecycleResult(@"C:\Users\a.bin", RecycleOutcome.Recycled, null),
            new RecycleResult(@"C:\Users\b.bin", RecycleOutcome.Refused, "too big"),
            new RecycleResult(@"C:\pagefile.sys", RecycleOutcome.Failed, "open"),
        });
        _prompts.Setup(p => p.ShowRecycleSummary(It.IsAny<string>(), 1)).Returns(RecycleSummaryChoice.DeleteRefusedPermanently);
        UserConfirms(true);
        ShellReturns(new RecycleResult(@"C:\Users\b.bin", RecycleOutcome.Deleted, null));

        await recycle.RunAsync([ItemAt(view, @"C:\Users\a.bin"), ItemAt(view, @"C:\Users\b.bin"), ItemAt(view, @"C:\pagefile.sys")]);

        _shell.Verify(s => s.DeletePermanentlyAsync(It.Is<IReadOnlyList<string>>(l => l.SequenceEqual(new[] { @"C:\Users\b.bin" }))), Times.Once);
        Assert.AreEqual(50, view.Tree!.Root.SizeOnDisk);
    }

    [TestMethod]
    public async Task given_case_twin_items_when_deleting_then_the_shell_is_asked_once_and_both_leave_the_tree()
    {
        var view = new TreeViewModel(Build([.. Layout, File(6, 2, "A.BIN", 7)]));
        var workflow = new PermanentDeleteWorkflow(view, _shell.Object, _prompts.Object);
        UserConfirms(true);
        IReadOnlyList<string>? sent = null;
        _shell.Setup(s => s.DeletePermanentlyAsync(It.IsAny<IReadOnlyList<string>>()))
            .Callback((IReadOnlyList<string> paths) => sent = paths)
            .ReturnsAsync((IReadOnlyList<string> paths) => paths.Select(p => new RecycleResult(p, RecycleOutcome.Deleted, null)).ToList());

        await workflow.RunAsync([ItemAt(view, @"C:\Users\a.bin"), ItemAt(view, @"C:\Users\A.BIN")]);

        Assert.HasCount(1, sent!);
        Assert.AreEqual(300, view.Tree!.Root.Children!.Single(c => c.Name == "Users").SizeOnDisk);
    }
}
