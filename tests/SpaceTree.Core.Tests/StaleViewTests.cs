using System.Globalization;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>A tree shown from an Index (Stale) and later swapped for a newer tree.</summary>
[TestClass]
[DoNotParallelize]
public sealed class StaleViewTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly DateTimeOffset ScannedAt = new(2026, 6, 1, 14, 30, 0, TimeSpan.FromHours(2));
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

    private static ItemTree Build(params ItemRecord[] records)
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        return builder.Build();
    }

    /// <summary>
    /// E:\ (3584)
    ///   Users (2560)
    ///     Ann (2048)
    ///       video.mp4 2048
    ///     notes.txt 512
    ///   pagefile.sys 1024
    ///   Empty (0)
    /// </summary>
    private static ItemTree OldTree(string root = @"E:\") => Build(
        Folder(1, 0, root),
        Folder(2, 1, "Users"),
        Folder(3, 2, "Ann"),
        File(4, 3, "video.mp4", 2048),
        File(5, 2, "notes.txt", 512),
        File(6, 1, "pagefile.sys", 1024),
        Folder(7, 1, "Empty"));

    private static string[] Names(TreeViewModel viewModel) => viewModel.Rows.Select(r => r.Name).ToArray();

    private static RowViewModel Row(TreeViewModel viewModel, string name) => viewModel.Rows.Single(r => r.Name == name);

    private static TreeViewModel StaleView()
    {
        var viewModel = new TreeViewModel(OldTree());
        viewModel.MarkStale(ScannedAt);
        return viewModel;
    }

    [TestMethod]
    public void given_finished_tree_when_shown_then_it_is_not_stale_and_has_no_banner()
    {
        var viewModel = new TreeViewModel(OldTree());

        Assert.IsFalse(viewModel.IsStale);
        Assert.IsNull(viewModel.StaleSince);
        Assert.IsNull(viewModel.Banner);
    }

    [TestMethod]
    public void given_tree_from_an_index_when_marked_stale_then_banner_says_updating_with_the_local_scan_time()
    {
        var viewModel = StaleView();

        Assert.IsTrue(viewModel.IsStale);
        Assert.AreEqual(ScannedAt, viewModel.StaleSince);
        Assert.AreEqual("Showing results from 06/01/2026 14:30, updating…", viewModel.Banner);
    }

    [TestMethod]
    public void given_stale_view_when_update_failed_then_banner_says_update_failed_and_tree_stays()
    {
        var viewModel = StaleView();

        viewModel.MarkUpdateFailed();

        Assert.IsTrue(viewModel.IsStale);
        Assert.AreEqual("Showing results from 06/01/2026 14:30: update failed", viewModel.Banner);
        CollectionAssert.AreEqual(new[] { @"E:\", "Users", "pagefile.sys", "Empty" }, Names(viewModel));
    }

    [TestMethod]
    public void given_stale_view_when_tree_replaced_then_it_is_no_longer_stale_and_banner_clears()
    {
        var viewModel = StaleView();
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        viewModel.ReplaceTree(OldTree());

        Assert.IsFalse(viewModel.IsStale);
        Assert.IsNull(viewModel.StaleSince);
        Assert.IsNull(viewModel.Banner);
        CollectionAssert.IsSubsetOf(
            new[] { nameof(TreeViewModel.Tree), nameof(TreeViewModel.IsStale), nameof(TreeViewModel.Banner) }, changed);
    }

    [TestMethod]
    public void given_new_tree_when_replaced_then_rows_show_the_new_tree()
    {
        var viewModel = StaleView();
        var newTree = Build(Folder(1, 0, @"E:\"), File(2, 1, "new.bin", 9999), Folder(3, 1, "Users"));

        viewModel.ReplaceTree(newTree);

        Assert.AreSame(newTree, viewModel.Tree);
        CollectionAssert.AreEqual(new[] { @"E:\", "new.bin", "Users" }, Names(viewModel));
        Assert.IsTrue(viewModel.Rows[0].IsExpanded);
    }

    [TestMethod]
    public void given_expanded_folders_when_tree_replaced_then_the_same_folders_are_expanded()
    {
        var viewModel = StaleView();
        viewModel.Expand(Row(viewModel, "Users"));
        viewModel.Expand(Row(viewModel, "Ann"));

        viewModel.ReplaceTree(OldTree());

        CollectionAssert.AreEqual(
            new[] { @"E:\", "Users", "Ann", "video.mp4", "notes.txt", "pagefile.sys", "Empty" }, Names(viewModel));
        Assert.IsTrue(Row(viewModel, "Users").IsExpanded);
        Assert.IsTrue(Row(viewModel, "Ann").IsExpanded);
    }

    [TestMethod]
    public void given_collapsed_root_when_tree_replaced_then_root_stays_collapsed()
    {
        var viewModel = StaleView();
        viewModel.Collapse(viewModel.Rows[0]);

        viewModel.ReplaceTree(OldTree());

        CollectionAssert.AreEqual(new[] { @"E:\" }, Names(viewModel));
        Assert.IsFalse(viewModel.Rows[0].IsExpanded);
    }

    [TestMethod]
    public void given_expanded_folder_deleted_since_when_tree_replaced_then_it_is_silently_dropped()
    {
        var viewModel = StaleView();
        viewModel.Expand(Row(viewModel, "Users"));
        viewModel.Expand(Row(viewModel, "Ann"));
        var newTree = Build(Folder(1, 0, @"E:\"), Folder(2, 1, "Users"), File(5, 2, "notes.txt", 512));

        viewModel.ReplaceTree(newTree);

        CollectionAssert.AreEqual(new[] { @"E:\", "Users", "notes.txt" }, Names(viewModel));
    }

    [TestMethod]
    public void given_selected_row_when_tree_replaced_then_the_same_path_is_selected()
    {
        var viewModel = StaleView();
        viewModel.Expand(Row(viewModel, "Users"));
        viewModel.SelectedRow = Row(viewModel, "notes.txt");

        viewModel.ReplaceTree(OldTree());

        Assert.IsNotNull(viewModel.SelectedRow);
        Assert.AreSame(Row(viewModel, "notes.txt"), viewModel.SelectedRow);
    }

    [TestMethod]
    public void given_selected_item_deleted_since_when_tree_replaced_then_nothing_is_selected()
    {
        var viewModel = StaleView();
        viewModel.SelectedRow = Row(viewModel, "pagefile.sys");

        viewModel.ReplaceTree(Build(Folder(1, 0, @"E:\"), Folder(2, 1, "Users")));

        Assert.IsNull(viewModel.SelectedRow);
    }

    [TestMethod]
    public void given_first_visible_row_when_tree_replaced_then_scroll_to_path_is_its_new_full_path()
    {
        var viewModel = StaleView();
        viewModel.Expand(Row(viewModel, "Users"));
        viewModel.FirstVisibleRow = Row(viewModel, "Ann");

        viewModel.ReplaceTree(OldTree());

        Assert.AreEqual(@"E:\Users\Ann", viewModel.ScrollToPath);
    }

    [TestMethod]
    public void given_first_visible_row_deleted_since_when_tree_replaced_then_scroll_to_path_is_its_nearest_remaining_ancestor()
    {
        var viewModel = StaleView();
        viewModel.Expand(Row(viewModel, "Users"));
        viewModel.FirstVisibleRow = Row(viewModel, "Ann");

        viewModel.ReplaceTree(Build(Folder(1, 0, @"E:\"), Folder(2, 1, "Users")));

        Assert.AreEqual(@"E:\Users", viewModel.ScrollToPath);
    }

    [TestMethod]
    public void given_index_from_another_drive_letter_when_tree_replaced_then_paths_match_below_the_scan_root()
    {
        // The same USB stick, scanned as E:\ last time and as F:\ now.
        var viewModel = StaleView();
        viewModel.Expand(Row(viewModel, "Users"));
        viewModel.SelectedRow = Row(viewModel, "Ann");

        viewModel.ReplaceTree(OldTree(@"F:\"));

        CollectionAssert.AreEqual(
            new[] { @"F:\", "Users", "Ann", "notes.txt", "pagefile.sys", "Empty" }, Names(viewModel));
        Assert.AreSame(Row(viewModel, "Ann"), viewModel.SelectedRow);
    }

    [TestMethod]
    public void given_names_differing_only_in_case_when_tree_replaced_then_they_match()
    {
        var viewModel = StaleView();
        viewModel.Expand(Row(viewModel, "Users"));

        viewModel.ReplaceTree(Build(Folder(1, 0, @"E:\"), Folder(2, 1, "USERS"), File(3, 2, "a.txt", 1)));

        CollectionAssert.AreEqual(new[] { @"E:\", "USERS", "a.txt" }, Names(viewModel));
    }

    [TestMethod]
    public void given_siblings_differing_only_in_case_when_tree_replaced_then_the_exact_name_is_selected()
    {
        var tree = Build(Folder(1, 0, @"E:\"), File(2, 1, "Data", 20), File(3, 1, "data", 10));
        var viewModel = new TreeViewModel(tree);
        viewModel.SelectedRow = Row(viewModel, "data");

        viewModel.ReplaceTree(Build(Folder(1, 0, @"E:\"), File(2, 1, "Data", 20), File(3, 1, "data", 10)));

        Assert.AreEqual("data", viewModel.SelectedRow?.Name);
    }
}
