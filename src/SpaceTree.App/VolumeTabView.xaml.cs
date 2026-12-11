using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>One Volume's tab: the Scan Root row, banners, Filter, tree grid, right-hand pane and status row.</summary>
internal sealed partial class VolumeTabView : UserControl
{
    private static readonly TimeSpan ApplyInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>The longest each timer tick spends applying records, so the UI thread stays responsive.</summary>
    private static readonly TimeSpan ApplyBudget = TimeSpan.FromMilliseconds(50);

    /// <summary>How long after the last keystroke the Filter is applied.</summary>
    private static readonly TimeSpan FilterDelay = TimeSpan.FromMilliseconds(250);

    private static readonly GridLength SplitterWidth = new(5);

    private readonly ITabHost _host;
    private readonly VolumeTabViewModel _vm;
    private readonly SingleScan _scans = new();
    private readonly DispatcherTimer _applyTimer;
    private readonly Stopwatch _scanStopwatch = new();
    private readonly DispatcherTimer _filterTimer = new() { Interval = FilterDelay };

    /// <summary>The Scan Root of the live Scan shown, saved as its Volume's Index once the Scan completes.</summary>
    private ScanRoot? _liveScanRoot;

    /// <summary>The Scan Root of the tree shown.</summary>
    private ScanRoot? _shownRoot;

    public VolumeTabView(ITabHost host, VolumeTabViewModel viewModel)
    {
        _host = host;
        _vm = viewModel;
        InitializeComponent();
        DataContext = viewModel;

        // Live Updates tick for the selected tab only, so only that tab (the one on screen) shows the indicator.
        _host.LiveUpdates.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LiveUpdates.IsTicking))
            {
                ShowLiveIndicator();
            }
        };
        IsVisibleChanged += (_, _) => ShowLiveIndicator();
        ShowLiveIndicator();
        HookGridContextMenu();

        ViewPane.DataContext = _host.Pane;
        _host.Pane.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ViewPaneViewModel.IsVisible))
            {
                ApplyPaneLayout();
            }
        };
        InitializeLargestFilesTab();
        InitializeFileTypesTab();
        InitializeTreemapTab();
        PaneHost.SizeChanged += (_, _) => ApplyPaneLayout();
        ApplyPaneLayout();
        _applyTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ApplyInterval };
        _applyTimer.Tick += ApplyTimer_Tick;
        _filterTimer.Tick += (_, _) => ApplyFilterNow();

        // Each new view model starts in its own sort order (Size on Disk descending): show its arrow. Deferred, because
        // the DataGrid clears every column's arrow when the new Rows reach its ItemsSource, after this event.
        TreeGrid.DataContextChanged += (_, _) => Dispatcher.BeginInvoke(ShowSortArrow, DispatcherPriority.Loaded);
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VolumeTabViewModel.View))
            {
                Dispatcher.BeginInvoke(ShowSortArrow, DispatcherPriority.Loaded);
            }
        };
    }

    private TreeViewModel ViewModel => _vm.View;

    private void ShowLiveIndicator() =>
        LiveIndicator.Visibility = IsVisible && _host.LiveUpdates.IsTicking ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Registers the pane's tabs, so the View menu knows its pane has views before the first tab exists.</summary>
    public static void RegisterPaneTabs(ViewPaneViewModel pane)
    {
        pane.AddTab(PaneTab.LargestFiles);
        pane.AddTab(PaneTab.FileTypes);
        pane.AddTab(PaneTab.Treemap);
    }

    /// <summary>The WPF right-click menu of the grid is open: no tick may change the tree under it.</summary>
    private void HookGridContextMenu()
    {
        IDisposable? suspension = null;
        TreeGrid.ContextMenu.Opened += (_, _) => suspension = _host.SuspendLiveUpdates();
        TreeGrid.ContextMenu.Closed += (_, _) =>
        {
            suspension?.Dispose();
            suspension = null;
        };
    }

    /// <summary>Shows or hides the pane's column, splitter and tabs at the remembered share of the width.</summary>
    private void ApplyPaneLayout()
    {
        var pane = _host.Pane;
        var visible = pane.IsVisible;
        ViewPane.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        PaneSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SplitterColumn.Width = visible ? SplitterWidth : new GridLength(0);
        PaneColumn.MinWidth = visible ? 100 : 0;
        var available = PaneHost.ActualWidth - SplitterWidth.Value;
        PaneColumn.Width = visible && available > 0
            ? new GridLength(Math.Clamp(pane.WidthFraction * available, PaneColumn.MinWidth, Math.Max(PaneColumn.MinWidth, available - TreeColumn.MinWidth)))
            : new GridLength(0);
    }

    /// <summary>The user dragged the splitter: remember the pane's new share of the width.</summary>
    private void PaneSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        var available = PaneHost.ActualWidth - SplitterWidth.Value;
        if (available > 0)
        {
            _host.Pane.WidthFraction = PaneColumn.ActualWidth / available;
        }
    }

    /// <summary>Picks the scanner for <paramref name="root"/> and shows the banner when elevating would give a Fast Scan.</summary>
    private IScanner ChooseScanner(ScanRoot root)
    {
        ElevationBanner.Visibility = _host.Coordinator.ShowElevationBanner(root.Volume) ? Visibility.Visible : Visibility.Collapsed;
        return _host.Coordinator.ChooseScanner(root.Volume);
    }

    private void RestartAsAdministrator_Click(object sender, RoutedEventArgs e) => _host.RestartAsAdministrator(_vm.ScanRoot);

    /// <summary>Shows an Index's tree, marked Stale, while a background Scan of the same Scan Root builds the tree that replaces it.</summary>
    public async void ShowStale(LaunchCoordinator launch, ScanRoot root, TreeViewModel view)
    {
        var ct = _scans.Start();
        ShowTree(root);

        // "Restart as administrator" relaunches with this Scan Root, as it does for a live Scan.
        ElevationBanner.Visibility = _host.Coordinator.ShowElevationBanner(root.Volume) ? Visibility.Visible : Visibility.Collapsed;
        _liveScanRoot = null;
        UseView(view, root);

        // On NTFS as administrator the Stale view is caught up from the change journal; elsewhere a Walk Scan replaces it.
        var catchUp = _host.CatchUp is { } coordinator && coordinator.IsAvailableFor(root.Volume) && _host.CatchUpGate.TryBegin(throttled: false) ? coordinator : null;
        try
        {
            await (catchUp?.UpdateStaleAsync(view, root, ct, _vm) ?? launch.UpdateAsync(view, root, ct, _vm));
        }
        finally
        {
            if (catchUp is not null)
            {
                _host.CatchUpGate.End();
            }
        }

        if (!ct.IsCancellationRequested && view.ScrollToPath is { } path)
        {
            ScrollToTop(view, path);
        }
    }

    /// <summary>Scrolls so the row with <paramref name="path"/> is the first visible one, as it was before a tree swap.</summary>
    private void ScrollToTop(TreeViewModel view, string path)
    {
        var index = -1;
        for (var i = 0; i < view.Rows.Count; i++)
        {
            if (view.Rows[i].Item.FullPath == path)
            {
                index = i;
                break;
            }
        }

        if (index >= 0 && FindScrollViewer(TreeGrid) is { } scrollViewer)
        {
            // The grid virtualises with item-based scrolling, so a vertical offset counts rows.
            TreeGrid.UpdateLayout();
            scrollViewer.ScrollToVerticalOffset(index);
        }
    }

    /// <summary>Keeps <see cref="TreeViewModel.FirstVisibleRow"/> current, so a tree swap can keep the scroll position.</summary>
    private void TreeGrid_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (ViewModel is { } view && e.OriginalSource is ScrollViewer { CanContentScroll: true })
        {
            var index = (int)e.VerticalOffset;
            view.FirstVisibleRow = index >= 0 && index < view.Rows.Count ? view.Rows[index] : null;
        }
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject element)
    {
        if (element is ScrollViewer scrollViewer)
        {
            return scrollViewer;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(element, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void ShowTree(ScanRoot root)
    {
        _shownRoot = root;
        _host.RootShown();
        ScanRootText.Text = root.Path;
        StatusText.Text = "";
    }

    /// <summary>The window is closing: stop applying records and cancel what runs.</summary>
    public void Shutdown()
    {
        _applyTimer.Stop();
        _scans.Cancel();
        ViewModel?.CancelRefreshes();
    }

    /// <summary>Opens the picker in the "+" tab; this tab keeps its tree and Scan until a pick on this Volume replaces them.</summary>
    private void Change_Click(object sender, RoutedEventArgs e) => _host.ShowPicker();

    /// <summary>
    /// Cancels any running Scan and replaces the tree with a live-filling Scan of <paramref name="root"/>,
    /// whose records the apply timer adds to the tree as they arrive.
    /// </summary>
    /// <param name="initialView">The tree to scan into, when the caller created it; otherwise a new one.</param>
    public async void StartScan(ScanRoot root, TreeViewModel? initialView = null)
    {
        var ct = _scans.Start();
        ShowTree(root);
        _liveScanRoot = root;
        var viewModel = initialView ?? new TreeViewModel();
        UseView(viewModel, root);

        // Replacing or abandoning this Scan (a new Scan, Change…, closing) cancels it like the Cancel button.
        ct.Register(viewModel.CancelScan);
        _scanStopwatch.Restart();
        _applyTimer.Start();
        try
        {
            // Fast Scan when running as administrator on local NTFS, otherwise Walk Scan.
            await viewModel.ScanAsync(new QueuedScanner(_host.ScanQueue, _vm, ChooseScanner(root)), root);
        }
        catch (Exception ex)
        {
            // A Scan that was replaced by a newer one has nothing left to report.
            if (!ct.IsCancellationRequested)
            {
                StatusText.Text = "Scan failed: " + ex.Message;
            }
        }
    }

    /// <summary>Applies queued records while scanning, and keeps going after the Scan ends until the last are applied.</summary>
    private void ApplyTimer_Tick(object? sender, EventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            _applyTimer.Stop();
            return;
        }

        try
        {
            viewModel.ApplyPendingRecords(ApplyBudget);
        }
        catch (Exception ex)
        {
            // A scanner bug (say, a repeated Item Id) must not take the window down; the partial tree stays.
            _applyTimer.Stop();
            viewModel.CancelScan();
            StatusText.Text = "Scan failed: " + ex.Message;
            return;
        }

        if (!viewModel.IsScanning)
        {
            _applyTimer.Stop();
            if (viewModel.Status == ScanStatus.Completed)
            {
                if (_host.Launch is { } launch && _liveScanRoot is { } root)
                {
                    // Copied here, where the tree changes; written on another thread.
                    _ = launch.SaveIfCompletedAsync(viewModel, root);
                }

                StatusText.Text = string.Format(CultureInfo.CurrentCulture, "Scanned in {0:F1} s", _scanStopwatch.Elapsed.TotalSeconds);
            }
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => ViewModel?.CancelScan();

    /// <summary>
    /// Brings the tree shown up to date from the change journal, silently falling back to a full Fast Scan when the journal can't
    /// be used. Does nothing while a Scan or another Catch-up runs, or when the Volume isn't NTFS or the app isn't administrator.
    /// </summary>
    public async Task RunCatchUpAsync(bool throttled)
    {
        if (_host.CatchUp is not { } catchUp || _shownRoot is not { } root || ViewModel is not { Tree: not null, IsScanning: false } view
            || !catchUp.IsAvailableFor(root.Volume) || !_host.CatchUpGate.TryBegin(throttled))
        {
            return;
        }

        try
        {
            // A new Scan, Change… or closing cancels the Catch-up, as it does a background Scan.
            var ct = _scans.Start();
            var outcome = await catchUp.RunAsync(view, root, ct, _vm);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (outcome == CatchUpOutcome.NeedsLiveScan)
            {
                StartScan(root);
            }
            else if (ReferenceEquals(ViewModel, view) && view.ScrollToPath is { } path)
            {
                ScrollToTop(view, path);
            }
        }
        catch (Exception)
        {
            // Silent: the tree stays as it was, and the next focus or Refresh tries again.
        }
        finally
        {
            _host.CatchUpGate.End();
        }
    }

    /// <summary>Sorts the tree in the view model instead of the grid, which would sort the flattened rows as one list.</summary>
    private void TreeGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (ViewModel is not { } tree || !Enum.TryParse<SortColumn>(e.Column.SortMemberPath, out var column))
        {
            return;
        }

        tree.SortBy(column);
        ShowSortArrow();
    }

    /// <summary>Shows the sort arrow on the view model's sort column only.</summary>
    private void ShowSortArrow()
    {
        var tree = ViewModel;
        foreach (var gridColumn in TreeGrid.Columns)
        {
            gridColumn.SortDirection = tree is not null && gridColumn.SortMemberPath == tree.SortColumn.ToString()
                ? tree.SortDirection == SortDirection.Ascending ? ListSortDirection.Ascending : ListSortDirection.Descending
                : null;
        }
    }

    private void ExpandToggle_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } tree || sender is not FrameworkElement { DataContext: RowViewModel row })
        {
            return;
        }

        if (row.IsExpanded)
        {
            tree.Collapse(row);
        }
        else
        {
            tree.Expand(row);
        }
    }
}
