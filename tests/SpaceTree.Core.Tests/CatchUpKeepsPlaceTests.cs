using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>Live Updates apply a Catch-up every 2 seconds: the selection, expanded folders and first visible row must stay put.</summary>
[TestClass]
[DoNotParallelize]
public sealed class CatchUpKeepsPlaceTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong id, ulong parentId, string name) =>
        new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, id);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size) =>
        new(id, parentId, name, size, size, Modified, ItemFlags.None, id);

    private static TreeViewModel Create()
    {
        var builder = new ItemTreeBuilder();
        builder.Add(Folder(1, 0, @"C:\"));
        builder.Add(Folder(2, 1, "Users"));
        builder.Add(Folder(3, 2, "Docs"));
        builder.Add(File(4, 3, "report.docx", 5000));
        builder.Add(File(5, 2, "notes.txt", 300));
        builder.Add(Folder(6, 1, "Music"));
        builder.Add(File(7, 6, "song.mp3", 9000));
        return new TreeViewModel(builder.Build());
    }

    private static RowViewModel RowFor(TreeViewModel view, string path) =>
        view.Rows.Single(r => string.Equals(r.Item.FullPath, path, StringComparison.OrdinalIgnoreCase));

    [TestMethod]
    public void given_selected_and_scrolled_when_catch_up_changes_sizes_elsewhere_then_selection_and_first_row_stay()
    {
        var view = Create();
        view.Expand(RowFor(view, @"C:\Users"));
        view.Expand(RowFor(view, @"C:\Users\Docs"));
        var selected = RowFor(view, @"C:\Users\Docs\report.docx");
        view.SelectedRow = selected;
        view.SelectedRows.Add(selected);
        view.FirstVisibleRow = RowFor(view, @"C:\Users\Docs");
        var grown = new FileState(7, true, [(6UL, "song.mp3")], 90_000, 90_000, Modified, ItemFlags.None);

        var result = view.ApplyCatchUp([grown], null);

        Assert.IsTrue(result.TreeChanged);
        Assert.AreEqual(@"C:\Users\Docs\report.docx", view.SelectedRow!.Item.FullPath);
        CollectionAssert.AreEqual(new[] { @"C:\Users\Docs\report.docx" }, view.SelectedRows.Select(r => r.Item.FullPath).ToArray());
        Assert.AreEqual(@"C:\Users\Docs", view.ScrollToPath);
        Assert.IsTrue(RowFor(view, @"C:\Users\Docs").IsExpanded);
    }

    [TestMethod]
    public void given_no_scroll_position_when_catch_up_applies_then_nothing_to_scroll_to()
    {
        var view = Create();
        var grown = new FileState(7, true, [(6UL, "song.mp3")], 90_000, 90_000, Modified, ItemFlags.None);

        view.ApplyCatchUp([grown], null);

        Assert.IsNull(view.ScrollToPath);
    }
}
