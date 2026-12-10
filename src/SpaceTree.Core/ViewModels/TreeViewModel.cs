using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>
/// The Item tree flattened into the list of currently visible rows, for a virtualised grid.
/// Either shows a finished tree, or runs a Scan whose records the UI thread applies with <see cref="ApplyPendingRecords"/>.
/// </summary>
public sealed partial class TreeViewModel : ObservableObject
{
    /// <summary>How many records are applied between checks of the time budget.</summary>
    private const int RecordsPerBudgetCheck = 256;

    private readonly ItemTreeBuilder _builder = new();
    private ItemTree? _tree;
    private ChannelItemSink? _sink;
    private CancellationTokenSource? _cancellation;
    private Task<ScanOutcome>? _scannerTask;
    private ScanProgress? _latestProgress;
    private ScanProgress? _shownProgress;
    private long _recordsApplied;
    private ScanStatus _status;
    private long _itemsFound;
    private string? _currentPath;
    private DateTimeOffset? _staleSince;
    private bool _staleUpdateFailed;
    private RowViewModel? _selectedRow;
    private ScanOutcome? _outcome;

    /// <summary>Folders a Refresh is running for.</summary>
    private readonly HashSet<Item> _refreshing = [];

    /// <summary>Cancels every running Refresh; replaced once used.</summary>
    private CancellationTokenSource _refreshCancellation = new();
    private SortColumn _sortColumn = SortColumn.SizeOnDisk;
    private SortDirection _sortDirection = SortDirection.Descending;
    private IComparer<Item> _order = ItemOrder.Default;

    /// <summary>An empty view, ready for <see cref="ScanAsync"/>. <paramref name="time"/> paces re-applying a Filter (the system clock when null).</summary>
    public TreeViewModel(TimeProvider? time = null)
    {
        InitializeFilter(time);
    }

    /// <summary>A view of a finished tree.</summary>
    public TreeViewModel(ItemTree tree, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        InitializeFilter(time);
        ShowRoot(tree);
    }

    /// <summary>The tree shown; null until a Scan has found its Scan Root.</summary>
    public ItemTree? Tree
    {
        get => _tree;
        private set => SetProperty(ref _tree, value);
    }

    /// <summary>Visible rows, in display order.</summary>
    public RowCollection Rows { get; } = [];

    /// <summary>The column the rows are sorted by; Size on Disk until <see cref="SortBy"/> is called.</summary>
    public SortColumn SortColumn
    {
        get => _sortColumn;
        private set => SetProperty(ref _sortColumn, value);
    }

    public SortDirection SortDirection
    {
        get => _sortDirection;
        private set => SetProperty(ref _sortDirection, value);
    }

    public ScanStatus Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(IsScanning));
                OnPropertyChanged(nameof(Banner));
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    public bool IsScanning => Status == ScanStatus.Scanning;

    /// <summary>A warning to show above the tree, or null when there is none.</summary>
    public string? Banner =>
        StaleSince is { } staleSince
            ? string.Format(
                CultureInfo.CurrentCulture,
                _staleUpdateFailed ? "Showing results from {0:g}: update failed" : "Showing results from {0:g}, updating…",
                staleSince.DateTime)
        : Status != ScanStatus.Cancelled ? null
        : _scannerTask?.IsFaulted == true ? "Scan failed: results incomplete"
        : "Scan cancelled: results incomplete";

    /// <summary>True while the tree shown comes from an Index and the Scan that will replace it hasn't (see <see cref="MarkStale"/>).</summary>
    public bool IsStale => StaleSince is not null;

    /// <summary>When the Scan behind a Stale tree completed, in the user's local time; null when the tree isn't Stale.</summary>
    public DateTimeOffset? StaleSince
    {
        get => _staleSince;
        private set
        {
            if (SetProperty(ref _staleSince, value))
            {
                OnPropertyChanged(nameof(IsStale));
                OnPropertyChanged(nameof(Banner));
            }
        }
    }

    /// <summary>The row selected in the grid; <see cref="ReplaceTree"/> selects the same path in the new tree.</summary>
    public RowViewModel? SelectedRow
    {
        get => _selectedRow;
        set => SetProperty(ref _selectedRow, value);
    }

    /// <summary>
    /// Every selected row (Ctrl/Shift-click), kept up to date by the App. <see cref="ReplaceTree"/> and
    /// <see cref="RefreshFolderAsync"/> select the same paths again.
    /// </summary>
    public ObservableCollection<RowViewModel> SelectedRows { get; } = [];

    /// <summary>
    /// The scanner and Scan Root for a Refresh of the folder at a path: a Walk Scan of just that folder. Refresh does
    /// nothing while it is null.
    /// </summary>
    public Func<string, (IScanner Scanner, ScanRoot Root)>? RefreshScanFor { get; set; }

    /// <summary>
    /// Raised once, on the calling (UI) thread, after any change to the tree: records applied, a tree replaced, a Catch-up or
    /// Refresh that changed it, or Items removed. Not raised when nothing changed. Views recompute from it.
    /// </summary>
    public event EventHandler? TreeChanged;

    /// <summary>Raised when a Refresh put its result in the tree.</summary>
    public event EventHandler? FolderRefreshed;

    /// <summary>
    /// Raised, with a message for the status bar, when a Refresh was started but couldn't be used: the Scan failed or didn't
    /// complete, or a Catch-up changed the tree meanwhile. Not raised when it was cancelled or there was nothing to refresh.
    /// </summary>
    public event EventHandler<string>? RefreshFailed;

    /// <summary>Counts Catch-ups that changed the tree: a Refresh that began before one holds an older picture and is dropped.</summary>
    private int _catchUpChanges;

    /// <summary>The topmost row the grid shows, kept up to date by the App so <see cref="ReplaceTree"/> can keep the scroll position.</summary>
    public RowViewModel? FirstVisibleRow { get; set; }

    /// <summary>
    /// After <see cref="ReplaceTree"/> or <see cref="RefreshFolderAsync"/>: the full path of the row to scroll to the top, the one that was first visible
    /// (or its nearest ancestor still there); null when there is nothing to scroll to.
    /// </summary>
    public string? ScrollToPath { get; private set; }

    /// <summary>The App calls this once it has scrolled to <see cref="ScrollToPath"/> for Show in tree, so a later Catch-up that changes nothing doesn't scroll back to it.</summary>
    public void ScrollToPathHandled() => ScrollToPath = null;

    /// <summary>
    /// Show in tree: expands every folder from the Scan Root down to <paramref name="item"/>, selects its row and sets
    /// <see cref="ScrollToPath"/> to it. <see cref="ScrollToPath"/> is announced even when its value is the same, so the grid scrolls again.
    /// </summary>
    public void Reveal(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);

        // A Filter that hides the Item would make it unreachable: drop the Filter first.
        if (_filterResult is { } filtered && !filtered.Visible.Contains(item))
        {
            SetFilter(null);
        }

        var ancestors = new List<Item>();
        for (var parent = item.Parent; parent is not null; parent = parent.Parent)
        {
            ancestors.Add(parent);
        }

        ancestors.Reverse();
        foreach (var ancestor in ancestors)
        {
            if (RowOf(ancestor) is not { } ancestorRow)
            {
                return;
            }

            Expand(ancestorRow);
        }

        if (RowOf(item) is not { } row)
        {
            return;
        }

        SelectedRow = row;
        if (SelectedRows.Count != 1 || !ReferenceEquals(SelectedRows[0], row))
        {
            SelectedRows.Clear();
            SelectedRows.Add(row);
        }

        ScrollToPath = item.FullPath;
        OnPropertyChanged(nameof(ScrollToPath));
    }

    /// <summary>What the scanner reported, once <see cref="Status"/> is Completed; otherwise null.</summary>
    public ScanOutcome? Outcome => Status == ScanStatus.Completed ? _outcome : null;

    /// <summary>Items the Scan has found so far.</summary>
    public long ItemsFound
    {
        get => _itemsFound;
        private set
        {
            if (SetProperty(ref _itemsFound, value))
            {
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    /// <summary>The folder the Scan was listing at its last progress report.</summary>
    public string? CurrentPath
    {
        get => _currentPath;
        private set
        {
            if (SetProperty(ref _currentPath, value))
            {
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    /// <summary>Status bar text: "Scanning… 123,456 Items, C:\Windows" while scanning, then the Item count.</summary>
    public string ProgressText => Status switch
    {
        ScanStatus.Idle => "",
        ScanStatus.Scanning when CurrentPath is not null =>
            string.Format(CultureInfo.CurrentCulture, "Scanning… {0:N0} Items, {1}", ItemsFound, CurrentPath),
        ScanStatus.Scanning => string.Format(CultureInfo.CurrentCulture, "Scanning… {0:N0} Items", ItemsFound),
        _ => string.Format(CultureInfo.CurrentCulture, "{0:N0} Items", ItemsFound),
    };

    /// <summary>
    /// Runs a Scan whose records are queued for <see cref="ApplyPendingRecords"/>. The task ends when the scanner does;
    /// <see cref="Status"/> leaves Scanning only once its last records have been applied.
    /// </summary>
    /// <exception cref="InvalidOperationException">This view model already shows a tree or a Scan.</exception>
    public async Task<ScanOutcome> ScanAsync(IScanner scanner, ScanRoot root)
    {
        ArgumentNullException.ThrowIfNull(scanner);
        ArgumentNullException.ThrowIfNull(root);
        if (_sink is not null || Tree is not null)
        {
            throw new InvalidOperationException("This view model already shows a tree; create a new one for each Scan.");
        }

        _sink = new ChannelItemSink();
        _cancellation = new CancellationTokenSource();
        Status = ScanStatus.Scanning;
        try
        {
            _scannerTask = scanner.ScanAsync(root, _sink, new LatestProgress(this), _cancellation.Token);
        }
        catch (Exception ex)
        {
            _scannerTask = Task.FromException<ScanOutcome>(ex);
        }

        return await _scannerTask.ConfigureAwait(false);
    }

    /// <summary>Asks the running Scan to stop; records it found but not yet applied are dropped. The rows shown so far stay.</summary>
    public void CancelScan() => _cancellation?.Cancel();

    /// <summary>Stops every running Refresh (the view is closing or being replaced); the tree stays as it is.</summary>
    public void CancelRefreshes()
    {
        _refreshCancellation.Cancel();
        _refreshCancellation = new CancellationTokenSource();
    }

    /// <summary>
    /// Adds queued scanner records to the tree until <paramref name="budget"/> runs out, then re-sorts the
    /// expanded rows whose children changed, in place, and shows the latest progress. Call it on the UI thread.
    /// </summary>
    /// <returns>True when any records were applied.</returns>
    public bool ApplyPendingRecords(TimeSpan budget)
    {
        if (_sink is null)
        {
            return false;
        }

        // Read before draining: if the scanner had ended, an empty queue afterwards means every record is applied.
        var scannerEnded = _scannerTask?.IsCompleted == true;
        if (scannerEnded && Status == ScanStatus.Scanning && _cancellation!.IsCancellationRequested)
        {
            // Cancelled while the last records were still queued: stop here and keep the tree as it is.
            while (_sink.TryTake(out _))
            {
            }

            EndScan(ScanStatus.Cancelled);
            return false;
        }

        var started = Stopwatch.GetTimestamp();
        var applied = 0;
        var drained = false;
        while (true)
        {
            if (!_sink.TryTake(out var record))
            {
                drained = true;
                break;
            }

            _builder.Add(record);
            applied++;
            if (applied % RecordsPerBudgetCheck == 0 && Stopwatch.GetElapsedTime(started) >= budget)
            {
                break;
            }
        }

        _recordsApplied += applied;
        if (applied > 0)
        {
            UpdateTreeAndRows();
            TreeChanged?.Invoke(this, EventArgs.Empty);
        }

        ShowLatestProgress();
        if (scannerEnded && drained && Status == ScanStatus.Scanning)
        {
            _outcome = _scannerTask!.IsCompletedSuccessfully ? _scannerTask.Result : null;
            EndScan(_scannerTask!.IsCompletedSuccessfully && _scannerTask.Result.Completed
                ? ScanStatus.Completed
                : ScanStatus.Cancelled);
        }

        return applied > 0;
    }

    /// <summary>Marks the tree shown as Stale: results from an Index whose Scan completed at <paramref name="scannedAt"/> (local time).</summary>
    public void MarkStale(DateTimeOffset scannedAt)
    {
        _staleUpdateFailed = false;
        StaleSince = scannedAt;
        OnPropertyChanged(nameof(Banner));
    }

    /// <summary>The Scan that was to replace the Stale tree was cancelled or failed: the Stale tree stays, and the banner says so.</summary>
    public void MarkUpdateFailed()
    {
        if (!IsStale || _staleUpdateFailed)
        {
            return;
        }

        _staleUpdateFailed = true;
        OnPropertyChanged(nameof(Banner));
    }

    /// <summary>
    /// Shows <paramref name="newTree"/> in place of the current tree and ends the Stale state. The folders that were expanded,
    /// the selection and the first visible row are found again by their path below the Scan Root (ignoring case), so a
    /// Volume back under another drive letter keeps them; those no longer there are dropped.
    /// </summary>
    /// <exception cref="InvalidOperationException">This view model is running a live Scan.</exception>
    public void ReplaceTree(ItemTree newTree)
    {
        ArgumentNullException.ThrowIfNull(newTree);
        if (_sink is not null)
        {
            throw new InvalidOperationException("A tree filled by a live Scan can't be replaced.");
        }

        var view = SaveView();
        Tree = newTree;
        RestoreView(view);
        StaleSince = null;
        _staleUpdateFailed = false;
        TreeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>False while a live Scan fills this view model: only a view of a finished tree (an Index, say) can show another tree.</summary>
    public bool CanReplaceTree => _sink is null;

    /// <summary>
    /// Catch-up: brings the tree up to date in place from the current state of the files the change journal reported (see
    /// <see cref="CatchUpReconciler.Apply"/>) and ends the Stale state. When anything changed, the rows are shown afresh with the
    /// same folders expanded and the same rows selected, found again by path.
    /// </summary>
    /// <returns>What the reconciler found; the tree stays Stale when it asks for a full Scan.</returns>
    /// <exception cref="InvalidOperationException">There is no tree yet, or a live Scan is running.</exception>
    public CatchUpResult ApplyCatchUp(IReadOnlyList<FileState> states, IReadOnlySet<ulong>? createdFileIds)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (Tree is not { } tree || IsScanning)
        {
            throw new InvalidOperationException("A Catch-up needs a finished tree.");
        }

        // Only a Catch-up that changes the rows has a scroll position to restore.
        ScrollToPath = null;
        var view = SaveView();
        var result = CatchUpReconciler.Apply(tree, states, createdFileIds);
        if (result.TreeChanged)
        {
            _catchUpChanges++;
            RestoreView(view);
        }

        if (!result.NeedsFullScan)
        {
            StaleSince = null;
            _staleUpdateFailed = false;
        }

        if (result.TreeChanged)
        {
            TreeChanged?.Invoke(this, EventArgs.Empty);
        }

        return result;
    }

    /// <summary>
    /// Refresh: Walk Scans the folder at <paramref name="path"/> (a file's parent folder for a file) with
    /// <see cref="RefreshScanFor"/> and puts the result in the tree in place of what was below it, updating the totals
    /// of every folder above it. Expanded folders, the selection and the first visible row are kept by path, as in
    /// <see cref="ReplaceTree"/>. Meanwhile the folder's row is <see cref="RowViewModel.IsRefreshing"/>. Call it on the
    /// UI thread.
    /// </summary>
    /// <returns>
    /// True when the tree was updated; false when there was nothing to refresh (no tree, a live Scan running, no such
    /// path, a Refresh of that folder already running) or the Scan failed or didn't complete, leaving the tree as it was.
    /// </returns>
    public async Task<bool> RefreshFolderAsync(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // Only a Refresh that changes the rows has a scroll position to restore.
        ScrollToPath = null;
        if (Tree is not { } tree || IsScanning || RefreshScanFor is not { } scanFor || FindByFullPath(tree.Root, path) is not { } item)
        {
            return false;
        }

        var folder = item.IsFolder ? item : item.Parent!;
        if (!_refreshing.Add(folder))
        {
            return false;
        }

        SetRefreshing(folder, true);
        var ct = _refreshCancellation.Token;
        var catchUpChanges = _catchUpChanges;
        try
        {
            var sink = new ChannelItemSink();
            ScanOutcome outcome;
            try
            {
                var (scanner, root) = scanFor(folder.FullPath);
                outcome = await scanner.ScanAsync(root, sink, progress: null, ct);
            }
            catch (Exception ex)
            {
                // The folder couldn't be scanned (the Volume went away, say): what is shown stays as it was.
                if (!ct.IsCancellationRequested)
                {
                    RefreshFailed?.Invoke(this, $"Refresh of {folder.FullPath} failed: {ex.Message}");
                }

                return false;
            }

            // Another Refresh or a tree swap may have taken the folder out of the tree meanwhile.
            if (ct.IsCancellationRequested || !ReferenceEquals(Tree, tree) || !tree.Contains(folder))
            {
                return false;
            }

            if (!outcome.Completed)
            {
                RefreshFailed?.Invoke(this, $"Refresh of {folder.FullPath} didn't complete");
                return false;
            }

            if (catchUpChanges != _catchUpChanges)
            {
                // A Catch-up applied newer changes while this Scan ran: putting its older result in would undo them.
                RefreshFailed?.Invoke(this, $"Refresh of {folder.FullPath} was dropped because the tree was updated meanwhile; try again");
                return false;
            }

            var records = new List<ItemRecord>();
            while (sink.TryTake(out var record))
            {
                records.Add(record);
            }

            var view = SaveView();
            try
            {
                tree.ReplaceSubtree(folder, records);
            }
            catch (ArgumentException ex)
            {
                // A scanner bug (no Scan Root, a repeated Id): ReplaceSubtree left the tree as it was.
                RefreshFailed?.Invoke(this, $"Refresh of {folder.FullPath} failed: {ex.Message}");
                return false;
            }

            RestoreView(view);
            FolderRefreshed?.Invoke(this, EventArgs.Empty);
            TreeChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        finally
        {
            _refreshing.Remove(folder);
            SetRefreshing(folder, false);
        }
    }

    /// <summary>
    /// Takes <paramref name="items"/> out of the tree (e.g. after Recycle), updating every total above them with no
    /// rescan, and shows the tree again with the same folders expanded and the remaining selection kept.
    /// </summary>
    public void RemoveItems(IReadOnlyCollection<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (Tree is not { } tree || items.Count == 0)
        {
            return;
        }

        var view = SaveView();
        var removed = false;
        foreach (var item in items)
        {
            if (item.Parent is not null && tree.Contains(item))
            {
                tree.Remove(item);
                removed = true;
            }
        }

        RestoreView(view);
        if (removed)
        {
            TreeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetRefreshing(Item folder, bool isRefreshing)
    {
        if (RowOf(folder) is { } row)
        {
            row.IsRefreshing = isRefreshing;
        }
    }

    /// <summary>The Item at a full path (ignoring case), or null when the tree has none.</summary>
    private static Item? FindByFullPath(Item root, string path)
    {
        var rootPath = root.Name;
        if (!path.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var below = path[rootPath.Length..];
        if (below.Length > 0 && !rootPath.EndsWith('\\'))
        {
            if (below[0] != '\\')
            {
                return null;
            }

            below = below[1..];
        }

        var names = below.Split('\\', StringSplitOptions.RemoveEmptyEntries).ToList();
        return Find(root, names) is (var item, Whole: true) ? item : null;
    }

    /// <summary>The expanded, selected and first visible rows, by path below the Scan Root, to show again after the tree changed.</summary>
    private sealed record ViewPaths(List<List<string>> Expanded, List<string>? Selected, List<List<string>> AllSelected, List<string>? FirstVisible);

    private ViewPaths SaveView() => new(
        Rows.Where(r => r.IsExpanded).Select(r => PathBelowRoot(r.Item)).ToList(),
        SelectedRow is { } selectedRow ? PathBelowRoot(selectedRow.Item) : null,
        SelectedRows.Select(r => PathBelowRoot(r.Item)).ToList(),
        FirstVisibleRow is { } firstVisibleRow ? PathBelowRoot(firstVisibleRow.Item) : null);

    /// <summary>
    /// Shows <see cref="Tree"/> afresh, expanding, selecting and scrolling to the paths in <paramref name="view"/> it
    /// still has; those no longer there are dropped.
    /// </summary>
    private void RestoreView(ViewPaths view)
    {
        var tree = Tree!;
        RefreshFilterResult();
        SelectedRow = null;
        SelectedRows.Clear();
        FirstVisibleRow = null;
        Rows.Clear();
        Rows.Add(NewRow(tree.Root, level: 0));

        // Rows were in display order, so every expanded folder's parent is expanded (and its row visible) before it.
        foreach (var path in view.Expanded)
        {
            if (Find(tree.Root, path) is (var item, Whole: true) && RowOf(item) is { } row)
            {
                Expand(row);
            }
        }

        RestoreSelection(view);
        ScrollToPath = view.FirstVisible is not null ? Find(tree.Root, view.FirstVisible).Item.FullPath : null;
    }

    /// <summary>Selects again the rows in <paramref name="view"/> that are shown now.</summary>
    private void RestoreSelection(ViewPaths view)
    {
        var tree = Tree!;

        // Thousands of rows can be selected: look rows up by Item rather than searching the list for each.
        var rowsByItem = Rows.ToDictionary(r => r.Item);
        if (view.Selected is not null && Find(tree.Root, view.Selected) is (var selectedItem, Whole: true))
        {
            SelectedRow = rowsByItem.GetValueOrDefault(selectedItem);
        }

        var selected = new HashSet<RowViewModel>(SelectedRows);
        foreach (var path in view.AllSelected)
        {
            if (Find(tree.Root, path) is (var item, Whole: true) && rowsByItem.TryGetValue(item, out var row) && selected.Add(row))
            {
                SelectedRows.Add(row);
            }
        }
    }

    /// <summary>The Names from just below the Scan Root down to <paramref name="item"/>.</summary>
    private static List<string> PathBelowRoot(Item item)
    {
        var names = new List<string>();
        for (; item.Parent is not null; item = item.Parent)
        {
            names.Add(item.Name);
        }

        names.Reverse();
        return names;
    }

    /// <summary>Follows <paramref name="path"/> down from <paramref name="root"/> as far as it exists (ignoring case).</summary>
    /// <returns>The deepest Item found (<paramref name="root"/> when not even the first Name exists), and whether all of the path was.</returns>
    private static (Item Item, bool Whole) Find(Item root, List<string> path)
    {
        var item = root;
        foreach (var name in path)
        {
            // An exact match first: a case-sensitive folder can hold both "Data" and "data".
            var child = item.Children?.FirstOrDefault(c => c.Name == name)
                ?? item.Children?.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            if (child is null)
            {
                return (item, false);
            }

            item = child;
        }

        return (item, true);
    }

    private RowViewModel NewRow(Item item, int level) =>
        new(item, level) { IsRefreshing = _refreshing.Contains(item), MatchCountText = MatchCountTextFor(item) };

    private RowViewModel? RowOf(Item item) => Rows.FirstOrDefault(r => ReferenceEquals(r.Item, item));

    /// <summary>
    /// Sorts every level by <paramref name="column"/>: a new column starts descending (Name ascending), the same
    /// column again flips the direction. The visible rows are reordered in place, so the same rows stay expanded.
    /// </summary>
    public void SortBy(SortColumn column)
    {
        if (column == SortColumn)
        {
            SortDirection = SortDirection == SortDirection.Ascending ? SortDirection.Descending : SortDirection.Ascending;
        }
        else
        {
            SortDirection = column == SortColumn.Name ? SortDirection.Ascending : SortDirection.Descending;
            SortColumn = column;
        }

        _order = (SortColumn, SortDirection) == (SortColumn.SizeOnDisk, SortDirection.Descending)
            ? ItemOrder.Default
            : ItemOrder.For(SortColumn, SortDirection);

        // Each update only reorders rows below the one being updated, so one pass sees every expanded row.
        for (var i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].IsExpanded)
            {
                UpdateChildRows(i);
            }
        }
    }

    /// <summary>Inserts the row's sorted children directly below it. Does nothing if it has none or is already expanded.</summary>
    public void Expand(RowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.IsExpanded || !row.HasChildren)
        {
            return;
        }

        var index = IndexOf(row);
        var children = SortedChildren(row.Item).Select(child => NewRow(child, row.Level + 1)).ToList();
        KeepingSelection(() => Rows.InsertRange(index + 1, children), removed: null);
        row.IsExpanded = true;
    }

    /// <summary>Removes every visible descendant of the row, however deep.</summary>
    public void Collapse(RowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.IsExpanded)
        {
            return;
        }

        var index = IndexOf(row);
        var end = BlockEnd(index);

        var removed = Rows.Skip(index + 1).Take(end - index - 1).ToHashSet();
        KeepingSelection(() => Rows.RemoveRange(index + 1, end - index - 1), removed);

        row.IsExpanded = false;
    }

    /// <summary>
    /// Runs a change of <see cref="Rows"/> that may be reported as one Reset, which makes a grid drop its selection and so
    /// empties <see cref="SelectedRows"/>: the rows selected before (and not <paramref name="removed"/>) are selected again.
    /// </summary>
    private void KeepingSelection(Func<bool> change, HashSet<RowViewModel>? removed)
    {
        var selected = SelectedRows.Where(r => removed is null || !removed.Contains(r)).ToList();
        var selectedRow = SelectedRow is { } current && (removed is null || !removed.Contains(current)) ? current : null;
        if (!change())
        {
            return;
        }

        if (!SelectedRows.SequenceEqual(selected))
        {
            SelectedRows.Clear();
            foreach (var row in selected)
            {
                SelectedRows.Add(row);
            }
        }

        SelectedRow = selectedRow;
    }

    private void ShowRoot(ItemTree tree)
    {
        Tree = tree;
        var root = NewRow(tree.Root, level: 0);
        Rows.Add(root);
        Expand(root);

        // During a Scan the Scan Root may have no children yet; it still opens expanded so they appear as they arrive.
        root.IsExpanded = true;
    }

    private void UpdateTreeAndRows()
    {
        if (Tree is null)
        {
            if (_builder.HasRoot)
            {
                ShowRoot(_builder.Build());
            }

            return;
        }

        var changed = _builder.SortChangedFolders();
        if (changed.Count == 0)
        {
            return;
        }

        // Rows only grow here, and each update touches only rows below the one being updated, so one pass sees every row.
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            if (!changed.Contains(row.Item))
            {
                // A sibling of a changed Item keeps its size, but its share of the grown parent changes.
                if (row.Item.Parent is { } parent && changed.Contains(parent))
                {
                    row.NotifyPercentOfParentChanged();
                }

                continue;
            }

            row.NotifyItemChanged();
            if (row.IsExpanded)
            {
                UpdateChildRows(i);
            }
        }
    }

    /// <summary>
    /// Brings an expanded row's visible children into its folder's current order without re-creating any:
    /// new children get new rows, and a child whose position changed moves together with its visible descendants.
    /// </summary>
    private void UpdateChildRows(int parentIndex)
    {
        var parent = Rows[parentIndex];
        var childLevel = parent.Level + 1;
        var shown = new HashSet<Item>();
        var end = BlockEnd(parentIndex);
        for (var i = parentIndex + 1; i < end; i++)
        {
            if (Rows[i].Level == childLevel)
            {
                shown.Add(Rows[i].Item);
            }
        }

        var position = parentIndex + 1;
        foreach (var child in SortedChildren(parent.Item))
        {
            if (!shown.Contains(child))
            {
                Rows.Insert(position++, NewRow(child, childLevel));
                continue;
            }

            var from = position;
            while (!ReferenceEquals(Rows[from].Item, child))
            {
                from = BlockEnd(from);
            }

            var blockLength = BlockEnd(from) - from;
            if (from != position)
            {
                for (var k = 0; k < blockLength; k++)
                {
                    Rows.Move(from + k, position + k);
                }
            }

            position += blockLength;
        }
    }

    /// <summary>
    /// A folder's children in the chosen order. The tree keeps them in <see cref="ItemOrder.Default"/> order,
    /// so only another order needs a sorted copy.
    /// </summary>
    private IReadOnlyList<Item> SortedChildren(Item folder)
    {
        IReadOnlyList<Item> children = folder.Children!;
        if (_filterResult is { } filter)
        {
            // Filtering keeps the order of the children it keeps.
            children = children.Where(filter.Visible.Contains).ToArray();
        }

        if (ReferenceEquals(_order, ItemOrder.Default))
        {
            return children;
        }

        var sorted = children.ToArray();
        Array.Sort(sorted, _order);
        return sorted;
    }

    /// <summary>The index just past the row at <paramref name="index"/> and all of its visible descendants.</summary>
    private int BlockEnd(int index)
    {
        var level = Rows[index].Level;
        var end = index + 1;
        while (end < Rows.Count && Rows[end].Level > level)
        {
            end++;
        }

        return end;
    }

    private void EndScan(ScanStatus status)
    {
        ShowLatestProgress();
        ItemsFound = _recordsApplied;
        CurrentPath = null;
        Status = status;
    }

    private void ShowLatestProgress()
    {
        var progress = Volatile.Read(ref _latestProgress);
        if (progress is null || ReferenceEquals(progress, _shownProgress))
        {
            return;
        }

        _shownProgress = progress;
        ItemsFound = progress.ItemsFound;
        CurrentPath = progress.CurrentPath;
    }

    private int IndexOf(RowViewModel row)
    {
        var index = Rows.IndexOf(row);
        return index >= 0 ? index : throw new ArgumentException("The row is not visible in this tree.", nameof(row));
    }

    /// <summary>Keeps only the newest report, from any thread; the UI thread shows it on its next apply.</summary>
    private sealed class LatestProgress(TreeViewModel owner) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => Volatile.Write(ref owner._latestProgress, value);
    }
}
