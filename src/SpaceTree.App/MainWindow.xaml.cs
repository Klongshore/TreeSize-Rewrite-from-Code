using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;
using SpaceTree.Scanners;

namespace SpaceTree.App;

public partial class MainWindow : Window
{
    private static readonly TimeSpan ApplyInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>The longest each timer tick spends applying records, so the UI thread stays responsive.</summary>
    private static readonly TimeSpan ApplyBudget = TimeSpan.FromMilliseconds(50);

    private readonly IVolumeProvider _volumes = new WindowsVolumeProvider();
    private readonly SingleScan _scans = new();
    private readonly DispatcherTimer _applyTimer;
    private readonly Stopwatch _scanStopwatch = new();
    private VolumePickerViewModel? _picker;

    /// <summary>Null until launch has opened the Index folder, and for good if it couldn't: Scans then aren't saved.</summary>
    private LaunchCoordinator? _launch;

    /// <summary>The Scan Root of the live Scan shown, saved as its Volume's Index once the Scan completes.</summary>
    private ScanRoot? _liveScanRoot;

    /// <summary>Shows or hides the right-hand pane (View > Side pane, Ctrl+Shift+P).</summary>
    public static readonly RoutedUICommand ToggleSidePaneCommand = new("Side pane", nameof(ToggleSidePaneCommand), typeof(MainWindow));

    /// <summary>Moves the focus to the Filter box (Ctrl+F).</summary>
    public static readonly RoutedUICommand FocusFilterCommand = new("Filter", nameof(FocusFilterCommand), typeof(MainWindow));

    /// <summary>How long after the last keystroke the Filter is applied.</summary>
    private static readonly TimeSpan FilterDelay = TimeSpan.FromMilliseconds(250);

    private static readonly GridLength SplitterWidth = new(5);

    private readonly DispatcherTimer _filterTimer = new() { Interval = FilterDelay };

    private readonly SettingsStore _settingsStore = new(SettingsFolder);
    private readonly ViewPaneViewModel _pane;

    public MainWindow()
    {
        _pane = new ViewPaneViewModel(_settingsStore.Load(), SavePaneSettings);
        InitializeComponent();
        InitializeLiveUpdates();
        SidePaneMenuItem.DataContext = _pane;
        ViewPane.DataContext = _pane;
        _pane.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ViewPaneViewModel.IsVisible))
            {
                ApplyPaneLayout();
            }
        };
        _pane.AvailableTabs.CollectionChanged += (_, _) => UpdateSidePaneMenuItem();
        InitializeLargestFilesTab();
        InitializeFileTypesTab();
        InitializeTreemapTab();
        UpdateSidePaneMenuItem();
        PaneHost.SizeChanged += (_, _) => ApplyPaneLayout();
        Title = AppInfo.Name;
        _applyTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ApplyInterval };
        _applyTimer.Tick += ApplyTimer_Tick;
        _filterTimer.Tick += (_, _) => ApplyFilterNow();

        // Each new view model starts in its own sort order (Size on Disk descending): show its arrow. Deferred, because
        // the DataGrid clears every column's arrow when the new Rows reach its ItemsSource, after this event.
        TreeGrid.DataContextChanged += (_, _) => Dispatcher.BeginInvoke(ShowSortArrow, DispatcherPriority.Loaded);

        Loaded += MainWindow_Loaded;
        Activated += MainWindow_Activated;
    }

    /// <summary>%LOCALAPPDATA%\{AppInfo.Name}: where settings.json lives.</summary>
    private static string SettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name);

    /// <summary>%LOCALAPPDATA%\{AppInfo.Name}\Indexes: one Index file per Volume.</summary>
    private static string IndexFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name, "Indexes");

    /// <summary>The pane saves its own copy of the settings: keep the Live updates choice, which it doesn't know about.</summary>
    private void SavePaneSettings(AppSettings settings) =>
        SaveSettings(settings with { LiveUpdates = _liveUpdates.IsEnabled });

    /// <summary>Remembering the settings is a courtesy: a folder that can't be written to must not break the app.</summary>
    private void SaveSettings(AppSettings settings)
    {
        try
        {
            _settingsStore.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Settings not saved: {ex.Message}");
        }
    }

    /// <summary>Shows the pane at its remembered share of the width, or collapses its column, splitter and tabs.</summary>
    private void ApplyPaneLayout()
    {
        var visible = _pane.IsVisible;
        ViewPane.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        PaneSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SplitterColumn.Width = visible ? SplitterWidth : new GridLength(0);
        PaneColumn.MinWidth = visible ? 100 : 0;
        var available = PaneHost.ActualWidth - SplitterWidth.Value;
        PaneColumn.Width = visible && available > 0
            ? new GridLength(Math.Clamp(_pane.WidthFraction * available, PaneColumn.MinWidth, Math.Max(PaneColumn.MinWidth, available - TreeColumn.MinWidth)))
            : new GridLength(0);
    }

    private void UpdateSidePaneMenuItem()
    {
        var hasTabs = _pane.AvailableTabs.Count > 0;
        SidePaneMenuItem.IsEnabled = hasTabs;
        SidePaneMenuItem.ToolTip = hasTabs ? null : "No views yet";
        CommandManager.InvalidateRequerySuggested();
    }

    private void ToggleSidePane_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _pane.AvailableTabs.Count > 0;

    private void ToggleSidePane_Executed(object sender, ExecutedRoutedEventArgs e) => _pane.IsOpen = !_pane.IsOpen;

    /// <summary>The user dragged the splitter: remember the pane's new share of the width.</summary>
    private void PaneSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        var available = PaneHost.ActualWidth - SplitterWidth.Value;
        if (available > 0)
        {
            _pane.WidthFraction = PaneColumn.ActualWidth / available;
        }
    }

    private TreeViewModel? ViewModel => DataContext as TreeViewModel;

    /// <summary>Scans the command-line Scan Root, else reopens the last-used Volume's Index Stale, else shows the picker.</summary>
    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var scanRootPath = ScanRootArgument.Parse(Environment.GetCommandLineArgs()[1..]);
        LaunchPlan plan;
        try
        {
            // Loading an Index and listing the Volumes read the disk: keep the window responsive meanwhile.
            plan = await Task.Run(() =>
            {
                var indexes = new IndexStore(IndexFolder, TimeProvider.System);
                _launch = new LaunchCoordinator(indexes, _volumes, root => _coordinator.ChooseScanner(root.Volume), TimeProvider.System);
                _catchUp = new CatchUpCoordinator(indexes, NtfsChangeJournal.TryOpen, _launch, _coordinator.IsAdministrator);
                return _launch.Plan(scanRootPath);
            });
            UpdateLiveUpdatesAvailability();
        }
        catch (Exception)
        {
            // No Index folder or no readable Index: launch as if there had never been one.
            plan = scanRootPath is null ? new LaunchPlan.ShowPicker() : new LaunchPlan.Scan(scanRootPath);
        }

        switch (plan)
        {
            case LaunchPlan.Scan scan:
                StartScan(scan.ScanRootPath);
                break;
            case LaunchPlan.ShowIndex index when _launch is not null:
                ShowStale(_launch, index.ScanRoot, index.View);
                break;
            default:
                ShowPicker();
                break;
        }
    }

    /// <summary>Shows an Index's tree, marked Stale, while a background Scan of the same Scan Root builds the tree that replaces it.</summary>
    private async void ShowStale(LaunchCoordinator launch, ScanRoot root, TreeViewModel view)
    {
        var ct = _scans.Start();
        ShowTree(root);

        // "Restart as administrator" relaunches with this Scan Root, as it does for a live Scan.
        _scanRoot = root;
        ElevationBanner.Visibility = _coordinator.ShowElevationBanner(root.Volume) ? Visibility.Visible : Visibility.Collapsed;
        _liveScanRoot = null;
        UseView(view, root);

        // On NTFS as administrator the Stale view is caught up from the change journal; elsewhere a Walk Scan replaces it.
        var catchUp = _catchUp is { } coordinator && coordinator.IsAvailableFor(root.Volume) && _catchUpGate.TryBegin(throttled: false) ? coordinator : null;
        try
        {
            await (catchUp?.UpdateStaleAsync(view, root, ct) ?? launch.UpdateAsync(view, root, ct));
        }
        finally
        {
            if (catchUp is not null)
            {
                _catchUpGate.End();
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
        UpdateLiveUpdatesAvailability();
        Picker.Visibility = Visibility.Collapsed;
        TreePanel.Visibility = Visibility.Visible;
        ScanRootText.Text = root.Path;
        StatusText.Text = "";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _applyTimer.Stop();
        _scans.Cancel();
        ViewModel?.CancelRefreshes();
        base.OnClosing(e);
    }

    /// <summary>Shows the Volume picker, listing the drives afresh.</summary>
    private void ShowPicker()
    {
        if (_picker is null)
        {
            _picker = new VolumePickerViewModel(_volumes);
            _picker.ScanRootChosen += (_, root) => StartScan(root);
            Picker.DataContext = _picker;
        }

        TreePanel.Visibility = Visibility.Collapsed;
        Picker.Visibility = Visibility.Visible;
        _picker.ReloadCommand.Execute(null);
    }

    /// <summary>Back to the picker; the tree can't be returned to, so a running Scan is cancelled.</summary>
    private void Change_Click(object sender, RoutedEventArgs e)
    {
        _scans.Cancel();
        ViewModel?.CancelRefreshes();
        ShowPicker();
    }

    /// <summary>Scans a path given on the command line; falls back to the picker if its Volume can't be read.</summary>
    private void StartScan(string path)
    {
        try
        {
            StartScan(new ScanRoot(path, _volumes.GetVolumeFor(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowPicker();
            MessageBox.Show(this, $"Can't scan {path}: {ex.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Cancels any running Scan and replaces the tree with a live-filling Scan of <paramref name="root"/>,
    /// whose records the apply timer adds to the tree as they arrive.
    /// </summary>
    private async void StartScan(ScanRoot root)
    {
        var ct = _scans.Start();
        ShowTree(root);
        _liveScanRoot = root;
        var viewModel = new TreeViewModel();
        UseView(viewModel, root);

        // Replacing or abandoning this Scan (a new Scan, Change…, closing) cancels it like the Cancel button.
        ct.Register(viewModel.CancelScan);
        _scanStopwatch.Restart();
        _applyTimer.Start();
        try
        {
            // Fast Scan when running as administrator on local NTFS, otherwise Walk Scan.
            await viewModel.ScanAsync(ChooseScanner(root), root);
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
                if (_launch is not null && _liveScanRoot is { } root)
                {
                    // Copied here, where the tree changes; written on another thread.
                    _ = _launch.SaveIfCompletedAsync(viewModel, root);
                }

                StatusText.Text = string.Format(CultureInfo.CurrentCulture, "Scanned in {0:F1} s", _scanStopwatch.Elapsed.TotalSeconds);
            }
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => ViewModel?.CancelScan();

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
