using CommunityToolkit.Mvvm.Input;

namespace SpaceTree.Core.ViewModels;

/// <summary>The app's own right-click menu items: Refresh, Copy path and Recycle… (disabled until Recycle exists).</summary>
public sealed class ContextMenuViewModel
{
    /// <summary>Clipboard text is for Windows, so lines end in CR LF whatever OS the Core runs on.</summary>
    private const string LineBreak = "\r\n";

    private readonly TreeViewModel _tree;
    private readonly IClipboard _clipboard;

    public ContextMenuViewModel(TreeViewModel tree, IClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(clipboard);
        _tree = tree;
        _clipboard = clipboard;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, AsyncRelayCommandOptions.AllowConcurrentExecutions);
        CopyPathCommand = new RelayCommand(CopyPath);
        RecycleCommand = new RelayCommand(() => { }, () => false);
    }

    /// <summary>The row the menu was opened on: the one right-clicked, or the selected one when opened from the keyboard.</summary>
    public RowViewModel? Target { get; set; }

    /// <summary>Walk Scans the target folder, or a file's parent folder, and puts the result in the tree.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Puts the full paths of the selected rows on the clipboard, one per line, in display order.</summary>
    public IRelayCommand CopyPathCommand { get; }

    /// <summary>Shown but disabled for now.</summary>
    public IRelayCommand RecycleCommand { get; }

    private Task RefreshAsync() =>
        (Target ?? _tree.SelectedRow) is { } row ? _tree.RefreshFolderAsync(row.Item.FullPath) : Task.CompletedTask;

    private void CopyPath()
    {
        var selected = new HashSet<RowViewModel>(_tree.SelectedRows);
        var paths = _tree.Rows.Where(selected.Contains).Select(r => r.Item.FullPath).ToList();
        if (paths.Count > 0)
        {
            _clipboard.SetText(string.Join(LineBreak, paths));
        }
    }
}
