using CommunityToolkit.Mvvm.Input;

namespace SpaceTree.Core.ViewModels;

/// <summary>
/// The app's own right-click menu items for any list of Items: Show in tree, Refresh (tree only), Copy path, Recycle…
/// (enabled when given a <see cref="RecycleWorkflow"/>) and Delete permanently… (enabled when given a <see cref="PermanentDeleteWorkflow"/>).
/// </summary>
public class ItemMenuViewModel
{
    /// <summary>Clipboard text is for Windows, so lines end in CR LF whatever OS the Core runs on.</summary>
    private const string LineBreak = "\r\n";

    private readonly IItemSelection _selection;
    private readonly TreeViewModel _tree;
    private readonly IClipboard _clipboard;
    private readonly RecycleWorkflow? _recycle;
    private readonly PermanentDeleteWorkflow? _permanentDelete;
    private readonly Func<Task>? _refreshVolume;
    private readonly bool _isTree;
    private readonly Action<Item>? _exportFolder;

    /// <param name="selection">The Items the menu acts on.</param>
    /// <param name="tree">The tree: Show in tree reveals an Item in it, and Refresh updates it.</param>
    /// <param name="isTree">True when the menu is the tree's own: it has Refresh and no Show in tree.</param>
    /// <param name="refreshVolume">
    /// What Refresh does where a Catch-up keeps the whole Volume current (NTFS, running as administrator): catch up the whole
    /// Volume instead of Walk Scanning one folder. Null elsewhere.
    /// </param>
    public ItemMenuViewModel(IItemSelection selection, TreeViewModel tree, IClipboard clipboard, RecycleWorkflow? recycle, Func<Task>? refreshVolume, bool isTree, PermanentDeleteWorkflow? permanentDelete = null, Action<Item>? exportFolder = null)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(clipboard);
        _selection = selection;
        _tree = tree;
        _clipboard = clipboard;
        _recycle = recycle;
        _permanentDelete = permanentDelete;
        _refreshVolume = refreshVolume;
        _isTree = isTree;
        _exportFolder = exportFolder;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => _isTree, AsyncRelayCommandOptions.AllowConcurrentExecutions);
        CopyPathCommand = new RelayCommand(CopyPath);
        RecycleCommand = new AsyncRelayCommand(RecycleAsync, () => _recycle is not null);
        PermanentDeleteCommand = new AsyncRelayCommand(PermanentDeleteAsync, () => _permanentDelete is not null);
        ShowInTreeCommand = new RelayCommand(ShowInTree, () => ShowInTreeVisible);
        ExportFolderCommand = new RelayCommand(ExportFolder, () => ExportFolderAvailable);
    }

    /// <summary>The row the tree's menu was opened on; always null for other lists.</summary>
    public RowViewModel? Target
    {
        get => (_selection as TreeSelection)?.Target;
        set
        {
            if (_selection is TreeSelection tree)
            {
                tree.Target = value;
            }
        }
    }

    /// <summary>True for the tree's menu: Refresh is shown there only.</summary>
    public bool ShowRefresh => _isTree;

    /// <summary>True when Show in tree is offered: one Item is selected, in a list other than the tree.</summary>
    public bool ShowInTreeVisible => !_isTree && _selection.SelectedItems.Count == 1;

    /// <summary>
    /// Walk Scans the target folder, or a file's parent folder, and puts the result in the tree; or, where a Catch-up is
    /// available, catches up the whole Volume.
    /// </summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>
    /// True when "Export this folder…" applies: this is the tree's menu, an export is wired up, and exactly one Item is
    /// selected (or targeted) and it is a folder that was scanned (not a Link).
    /// </summary>
    public bool ExportFolderAvailable => ExportFolderVisible && SingleFolder() is not null;

    /// <summary>True for the tree's menu when an export is wired up: "Export this folder…" is shown there, greyed unless <see cref="ExportFolderAvailable"/>.</summary>
    public bool ExportFolderVisible => _isTree && _exportFolder is not null;

    /// <summary>Asks the App to export the one selected folder; does nothing for anything else.</summary>
    public IRelayCommand ExportFolderCommand { get; }

    /// <summary>Expands the tree down to the one selected Item and selects it.</summary>
    public IRelayCommand ShowInTreeCommand { get; }

    /// <summary>Puts the full paths of the selected rows on the clipboard, one per line, in display order.</summary>
    public IRelayCommand CopyPathCommand { get; }

    /// <summary>Recycles the selected rows (or the target row when none is selected), after the user confirms.</summary>
    public IAsyncRelayCommand RecycleCommand { get; }

    /// <summary>Permanently deletes the selected rows (or the target row when none is selected), after the user confirms.</summary>
    public IAsyncRelayCommand PermanentDeleteCommand { get; }

    private Task RefreshAsync()
    {
        if (_refreshVolume is not null)
        {
            return _refreshVolume();
        }

        return (Target ?? _tree.SelectedRow) is { } row ? _tree.RefreshFolderAsync(row.Item.FullPath) : Task.CompletedTask;
    }

    /// <summary>The Items the menu acts on.</summary>
    public IReadOnlyList<Item> TargetItems() => _selection.SelectedItems;

    private void ShowInTree()
    {
        if (_selection.SelectedItems is [var item])
        {
            _tree.Reveal(item);
        }
    }

    private Item? SingleFolder() =>
        _selection.SelectedItems is [{ Children: not null } folder] ? folder : null;

    private void ExportFolder()
    {
        if (_exportFolder is not null && _isTree && SingleFolder() is { } folder)
        {
            _exportFolder(folder);
        }
    }

    private Task RecycleAsync() => _recycle is null ? Task.CompletedTask : _recycle.RunAsync(TargetItems());

    private Task PermanentDeleteAsync() => _permanentDelete is null ? Task.CompletedTask : _permanentDelete.RunAsync(TargetItems());

    private void CopyPath()
    {
        var paths = _selection.SelectedItems.Select(i => i.FullPath).ToList();
        if (paths.Count > 0)
        {
            _clipboard.SetText(string.Join(LineBreak, paths));
        }
    }
}
