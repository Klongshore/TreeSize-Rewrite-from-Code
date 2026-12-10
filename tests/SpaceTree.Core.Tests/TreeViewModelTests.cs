using System.Globalization;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class TreeViewModelTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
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

    /// <summary>
    /// C:\ (3584)
    ///   Users (2560)
    ///     Ann (2048)
    ///       video.mp4 2048
    ///     notes.txt 512
    ///   pagefile.sys 1024
    ///   Empty (0)
    /// </summary>
    private static TreeViewModel CreateViewModel()
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in new[]
                 {
                     Folder(1, 0, @"C:\"),
                     Folder(2, 1, "Users"),
                     Folder(3, 2, "Ann"),
                     File(4, 3, "video.mp4", 2048),
                     File(5, 2, "notes.txt", 512),
                     File(6, 1, "pagefile.sys", 1024),
                     Folder(7, 1, "Empty"),
                 })
        {
            builder.Add(record);
        }

        return new TreeViewModel(builder.Build());
    }

    private static string[] Names(TreeViewModel viewModel) => viewModel.Rows.Select(r => r.Name).ToArray();

    private static RowViewModel Row(TreeViewModel viewModel, string name) => viewModel.Rows.Single(r => r.Name == name);

    [TestMethod]
    public void given_new_tree_when_shown_then_root_is_expanded_with_its_sorted_children_below()
    {
        var viewModel = CreateViewModel();

        CollectionAssert.AreEqual(new[] { @"C:\", "Users", "pagefile.sys", "Empty" }, Names(viewModel));
        Assert.IsTrue(viewModel.Rows[0].IsExpanded);
        Assert.AreEqual(0, viewModel.Rows[0].Level);
        Assert.AreEqual(1, Row(viewModel, "Users").Level);
    }

    [TestMethod]
    public void given_collapsed_row_when_expanded_then_sorted_children_inserted_right_below_it()
    {
        var viewModel = CreateViewModel();
        var users = Row(viewModel, "Users");

        viewModel.Expand(users);

        CollectionAssert.AreEqual(new[] { @"C:\", "Users", "Ann", "notes.txt", "pagefile.sys", "Empty" }, Names(viewModel));
        Assert.IsTrue(users.IsExpanded);
        Assert.AreEqual(2, Row(viewModel, "Ann").Level);
    }

    [TestMethod]
    public void given_expanded_row_when_collapsed_then_all_descendants_removed()
    {
        var viewModel = CreateViewModel();
        var users = Row(viewModel, "Users");
        viewModel.Expand(users);
        viewModel.Expand(Row(viewModel, "Ann"));

        viewModel.Collapse(users);

        CollectionAssert.AreEqual(new[] { @"C:\", "Users", "pagefile.sys", "Empty" }, Names(viewModel));
        Assert.IsFalse(users.IsExpanded);
    }

    [TestMethod]
    public void given_expanded_root_when_collapsed_then_only_root_remains()
    {
        var viewModel = CreateViewModel();
        viewModel.Expand(Row(viewModel, "Users"));

        viewModel.Collapse(viewModel.Rows[0]);

        CollectionAssert.AreEqual(new[] { @"C:\" }, Names(viewModel));
    }

    [TestMethod]
    public void given_expanded_row_when_expanded_again_then_rows_unchanged()
    {
        var viewModel = CreateViewModel();
        var users = Row(viewModel, "Users");
        viewModel.Expand(users);

        viewModel.Expand(users);

        CollectionAssert.AreEqual(new[] { @"C:\", "Users", "Ann", "notes.txt", "pagefile.sys", "Empty" }, Names(viewModel));
    }

    [TestMethod]
    public void given_file_or_empty_folder_when_expanded_then_nothing_happens()
    {
        var viewModel = CreateViewModel();

        viewModel.Expand(Row(viewModel, "pagefile.sys"));
        viewModel.Expand(Row(viewModel, "Empty"));

        CollectionAssert.AreEqual(new[] { @"C:\", "Users", "pagefile.sys", "Empty" }, Names(viewModel));
        Assert.IsFalse(Row(viewModel, "Empty").IsExpanded);
    }

    [TestMethod]
    public void given_rows_when_shown_then_has_children_reflects_visible_contents()
    {
        var viewModel = CreateViewModel();

        Assert.IsTrue(Row(viewModel, "Users").HasChildren);
        Assert.IsFalse(Row(viewModel, "pagefile.sys").HasChildren);
        Assert.IsFalse(Row(viewModel, "Empty").HasChildren);
    }

    [TestMethod]
    public void given_row_when_shown_then_size_on_disk_and_text_come_from_its_item()
    {
        var viewModel = CreateViewModel();

        var users = Row(viewModel, "Users");

        Assert.AreEqual(2560L, users.SizeOnDisk);
        Assert.AreEqual("2.50 KB", users.SizeOnDiskText);
        Assert.AreEqual("Users", users.Item.Name);
    }

    [TestMethod]
    public void given_row_when_expanded_then_is_expanded_change_is_notified()
    {
        var viewModel = CreateViewModel();
        var users = Row(viewModel, "Users");
        var changed = new List<string?>();
        users.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        viewModel.Expand(users);

        CollectionAssert.Contains(changed, nameof(RowViewModel.IsExpanded));
    }

    private static TreeViewModel CreateBigFolderViewModel(int files)
    {
        var builder = new ItemTreeBuilder();
        builder.Add(Folder(1, 0, @"C:\"));
        builder.Add(Folder(2, 1, "Big"));
        for (var i = 0; i < files; i++)
        {
            builder.Add(File((ulong)(10 + i), 2, $"f{i:D5}.bin", 100 + i));
        }

        return new TreeViewModel(builder.Build());
    }

    [TestMethod]
    public void given_very_large_folder_when_expanded_and_collapsed_then_rows_change_with_one_notification_each()
    {
        var viewModel = CreateBigFolderViewModel(5000);
        var notifications = 0;
        viewModel.Rows.CollectionChanged += (_, _) => notifications++;
        var big = Row(viewModel, "Big");

        viewModel.Expand(big);

        Assert.AreEqual(1, notifications);
        Assert.HasCount(5002, viewModel.Rows);

        viewModel.Collapse(big);

        Assert.AreEqual(2, notifications);
        Assert.HasCount(2, viewModel.Rows);
    }

    [TestMethod]
    public void given_selection_when_a_large_folder_is_expanded_then_the_selection_is_kept()
    {
        var viewModel = CreateBigFolderViewModel(5000);
        var big = Row(viewModel, "Big");
        viewModel.SelectedRow = big;
        viewModel.SelectedRows.Add(big);
        // A grid drops its selection on Reset and the App copies that to the view model.
        viewModel.Rows.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                viewModel.SelectedRows.Clear();
                viewModel.SelectedRow = null;
            }
        };

        viewModel.Expand(big);

        CollectionAssert.AreEqual(new[] { big }, viewModel.SelectedRows.ToArray());
        Assert.AreSame(big, viewModel.SelectedRow);
    }

    [TestMethod]
    public void given_small_folder_when_expanded_then_rows_still_change_one_by_one()
    {
        var viewModel = CreateBigFolderViewModel(10);
        var notifications = 0;
        viewModel.Rows.CollectionChanged += (_, _) => notifications++;

        viewModel.Expand(Row(viewModel, "Big"));

        Assert.AreEqual(10, notifications);
    }
}
