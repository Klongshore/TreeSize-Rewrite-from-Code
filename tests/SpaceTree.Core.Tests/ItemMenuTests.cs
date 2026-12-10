using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>The right-click menu over any list of Items, and Show in tree.</summary>
[TestClass]
public sealed class ItemMenuTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static ItemRecord Folder(ulong id, ulong parentId, string name) => new(id, parentId, name, 0, 0, Modified, ItemFlags.Folder, 0);

    private static ItemRecord File(ulong id, ulong parentId, string name, long size) => new(id, parentId, name, size, size, Modified, ItemFlags.None, 0);

    /// <summary>C:\ > Users > Ann > Videos > video.mp4, with notes.txt beside Users.</summary>
    private static TreeViewModel CreateTree()
    {
        var builder = new ItemTreeBuilder();
        foreach (var record in new[]
                 {
                     Folder(1, 0, @"C:\"),
                     Folder(2, 1, "Users"),
                     Folder(3, 2, "Ann"),
                     Folder(4, 3, "Videos"),
                     File(5, 4, "video.mp4", 2048),
                     File(6, 1, "notes.txt", 512),
                 })
        {
            builder.Add(record);
        }

        return new TreeViewModel(builder.Build());
    }

    private static Item ItemAt(TreeViewModel tree, string path) => Flatten(tree.Tree!.Root).Single(i => i.FullPath == path);

    private static IEnumerable<Item> Flatten(Item item) => new[] { item }.Concat((item.Children ?? []).SelectMany(Flatten));

    private static IItemSelection Selection(params Item[] items)
    {
        var selection = new Mock<IItemSelection>();
        selection.SetupGet(s => s.SelectedItems).Returns(items);
        return selection.Object;
    }

    private static ItemMenuViewModel Menu(IItemSelection selection, TreeViewModel tree, IClipboard? clipboard = null, bool isTree = false) =>
        new(selection, tree, clipboard ?? Mock.Of<IClipboard>(), recycle: null, refreshVolume: null, isTree);

    [TestMethod]
    public void given_items_selected_in_a_list_when_copy_path_then_their_paths_go_on_the_clipboard_one_per_line()
    {
        var tree = CreateTree();
        var clipboard = new Mock<IClipboard>();
        var menu = Menu(Selection(ItemAt(tree, @"C:\notes.txt"), ItemAt(tree, @"C:\Users")), tree, clipboard.Object);

        menu.CopyPathCommand.Execute(null);

        clipboard.Verify(c => c.SetText("C:\\notes.txt\r\nC:\\Users"), Times.Once);
    }

    [TestMethod]
    public void given_items_selected_in_a_list_when_recycle_then_the_workflow_gets_those_items()
    {
        var tree = CreateTree();
        var shell = new Mock<IShellOperations>();
        var prompts = new Mock<IUserPrompts>();
        prompts.Setup(p => p.ConfirmRecycle(It.IsAny<IReadOnlyList<string>>(), It.IsAny<long>())).Returns(false);
        var workflow = new RecycleWorkflow(tree, shell.Object, prompts.Object);
        var menu = new ItemMenuViewModel(Selection(ItemAt(tree, @"C:\notes.txt")), tree, Mock.Of<IClipboard>(), workflow, null, isTree: false);

        menu.RecycleCommand.Execute(null);

        prompts.Verify(p => p.ConfirmRecycle(It.Is<IReadOnlyList<string>>(paths => paths.SequenceEqual(new[] { @"C:\notes.txt" })), It.IsAny<long>()), Times.Once);
    }

    [TestMethod]
    public void given_one_item_selected_in_a_list_when_menu_built_then_show_in_tree_is_enabled()
    {
        var tree = CreateTree();
        var menu = Menu(Selection(ItemAt(tree, @"C:\notes.txt")), tree);

        Assert.IsTrue(menu.ShowInTreeCommand.CanExecute(null));
        Assert.IsTrue(menu.ShowInTreeVisible);
    }

    [TestMethod]
    public void given_two_items_selected_in_a_list_when_menu_built_then_show_in_tree_is_disabled()
    {
        var tree = CreateTree();
        var menu = Menu(Selection(ItemAt(tree, @"C:\notes.txt"), ItemAt(tree, @"C:\Users")), tree);

        Assert.IsFalse(menu.ShowInTreeCommand.CanExecute(null));
        Assert.IsFalse(menu.ShowInTreeVisible);
    }

    [TestMethod]
    public void given_the_tree_menu_when_built_then_show_in_tree_is_disabled_and_refresh_is_shown()
    {
        var tree = CreateTree();
        var menu = Menu(Selection(ItemAt(tree, @"C:\notes.txt")), tree, isTree: true);

        Assert.IsFalse(menu.ShowInTreeCommand.CanExecute(null));
        Assert.IsTrue(menu.ShowRefresh);
    }

    [TestMethod]
    public void given_a_list_menu_when_built_then_refresh_is_hidden()
    {
        var tree = CreateTree();
        var menu = Menu(Selection(ItemAt(tree, @"C:\notes.txt")), tree);

        Assert.IsFalse(menu.ShowRefresh);
        Assert.IsFalse(menu.RefreshCommand.CanExecute(null));
    }

    [TestMethod]
    public void given_one_item_selected_in_a_list_when_show_in_tree_then_the_tree_reveals_it()
    {
        var tree = CreateTree();
        var menu = Menu(Selection(ItemAt(tree, @"C:\Users\Ann\Videos\video.mp4")), tree);

        menu.ShowInTreeCommand.Execute(null);

        Assert.AreEqual(@"C:\Users\Ann\Videos\video.mp4", tree.SelectedRow!.Item.FullPath);
    }

    [TestMethod]
    public void given_an_item_three_levels_down_in_collapsed_folders_when_revealed_then_its_folders_open_its_row_is_selected_and_scroll_path_is_set()
    {
        var tree = CreateTree();
        CollectionAssert.AreEqual(new[] { @"C:\", "Users", "notes.txt" }, tree.Rows.Select(r => r.Name).ToArray());

        tree.Reveal(ItemAt(tree, @"C:\Users\Ann\Videos\video.mp4"));

        CollectionAssert.AreEqual(new[] { @"C:\", "Users", "Ann", "Videos", "video.mp4", "notes.txt" }, tree.Rows.Select(r => r.Name).ToArray());
        Assert.AreEqual("video.mp4", tree.SelectedRow!.Name);
        CollectionAssert.AreEqual(new[] { tree.SelectedRow }, tree.SelectedRows.ToArray());
        Assert.AreEqual(@"C:\Users\Ann\Videos\video.mp4", tree.ScrollToPath);
    }

    [TestMethod]
    public void given_the_same_item_revealed_twice_when_revealed_again_then_scroll_path_is_announced_again()
    {
        var tree = CreateTree();
        var item = ItemAt(tree, @"C:\notes.txt");
        tree.Reveal(item);
        var raised = 0;
        tree.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(TreeViewModel.ScrollToPath) ? 1 : 0;

        tree.Reveal(item);

        Assert.AreEqual(1, raised);
    }

    [TestMethod]
    public void given_rows_selected_in_the_tree_when_the_tree_selection_is_read_then_items_come_in_display_order()
    {
        var tree = CreateTree();
        tree.SelectedRows.Add(tree.Rows.Single(r => r.Name == "notes.txt"));
        tree.SelectedRows.Add(tree.Rows.Single(r => r.Name == "Users"));

        var items = new TreeSelection(tree).SelectedItems;

        CollectionAssert.AreEqual(new[] { "Users", "notes.txt" }, items.Select(i => i.Name).ToArray());
    }

    [TestMethod]
    public void given_one_folder_selected_in_the_tree_when_export_folder_then_the_hook_gets_that_folder()
    {
        var tree = CreateTree();
        var exported = new List<Item>();
        var folder = ItemAt(tree, @"C:\Users");
        var menu = new ItemMenuViewModel(Selection(folder), tree, Mock.Of<IClipboard>(), null, null, isTree: true, exportFolder: exported.Add);

        menu.ExportFolderCommand.Execute(null);

        Assert.IsTrue(menu.ExportFolderAvailable);
        CollectionAssert.AreEqual(new[] { folder }, exported);
    }

    [TestMethod]
    public void given_a_file_or_several_items_selected_when_export_folder_then_nothing_is_exported_and_it_is_unavailable()
    {
        var tree = CreateTree();
        var exported = new List<Item>();
        var file = new ItemMenuViewModel(Selection(ItemAt(tree, @"C:\notes.txt")), tree, Mock.Of<IClipboard>(), null, null, isTree: true, exportFolder: exported.Add);
        var two = new ItemMenuViewModel(Selection(ItemAt(tree, @"C:\Users"), ItemAt(tree, @"C:\notes.txt")), tree, Mock.Of<IClipboard>(), null, null, isTree: true, exportFolder: exported.Add);

        file.ExportFolderCommand.Execute(null);
        two.ExportFolderCommand.Execute(null);

        Assert.IsFalse(file.ExportFolderAvailable);
        Assert.IsFalse(two.ExportFolderAvailable);
        Assert.IsEmpty(exported);
    }
}
