using CommunityToolkit.Mvvm.Input;

namespace SpaceTree.Core.ViewModels;

/// <summary>The app's own right-click menu items: Refresh, Copy path and Recycle… (enabled when given a <see cref="RecycleWorkflow"/>).</summary>
public sealed class ContextMenuViewModel
{
    /// <summary>Clipboard text is for Windows, so lines end in CR LF whatever OS the Core runs on.</summary>
    private const string LineBreak = "\r\n";

    private readonly TreeViewModel _tree;
    private readonly IClipboard _clipboard;
    private readonly RecycleWorkflow? _recycle;
    private readonly Func<Task>? _refreshVolume;

    /// <param name="refreshVolume">
    /// What Refresh does where a Catch-up keeps the whole Volume current (NTFS, running as administrator): catch up the whole
    /// Volume instead of Walk Scanning one folder. Null elsewhere.
    /// </param>
    public ContextMenuViewModel(TreeViewModel tree, IClipboard clipboard, RecycleWorkflow? recycle = null, Func<Task>? refreshVolume = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(clipboard);
        _tree = tree;
        _clipboard = clipboard;
        _recycle = recycle;
        _refreshVolume = refreshVolume;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, AsyncRelayCommandOptions.AllowConcurrentExecutions);
        CopyPathCommand = new RelayCommand(CopyPath);
        RecycleCommand = new AsyncRelayCommand(RecycleAsync, () => _recycle is not null);
    }

    /// <summary>The row the menu was opened on: the one right-clicked, or the selected one when opened from the keyboard.</summary>
    public RowViewModel? Target { get; set; }

    /// <summary>
    /// Walk Scans the target folder, or a file's parent folder, and puts the result in the tree; or, where a Catch-up is
    /// available, catches up the whole Volume.
    /// </summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Puts the full paths of the selected rows on the clipboard, one per line, in display order.</summary>
    public IRelayCommand CopyPathCommand { get; }

    /// <summary>Recycles the selected rows (or the target row when none is selected), after the user confirms.</summary>
    public IAsyncRelayCommand RecycleCommand { get; }

    private Task RefreshAsync()
    {
        if (_refreshVolume is not null)
        {
            return _refreshVolume();
        }

        return (Target ?? _tree.SelectedRow) is { } row ? _tree.RefreshFolderAsync(row.Item.FullPath) : Task.CompletedTask;
    }

    /// <summary>The Items the menu acts on: the selected rows, or the target row when none is selected.</summary>
    public IReadOnlyList<Item> TargetItems()
    {
        var items = _tree.SelectedRows.Select(r => r.Item).ToList();
        if (items.Count == 0 && Target is { } target)
        {
            items.Add(target.Item);
        }

        return items;
    }

    private Task RecycleAsync() => _recycle is null ? Task.CompletedTask : _recycle.RunAsync(TargetItems());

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
