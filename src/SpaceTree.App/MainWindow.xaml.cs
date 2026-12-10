using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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

    private readonly IScanner _scanner = new WalkScanner();
    private readonly IVolumeProvider _volumes = new WindowsVolumeProvider();
    private readonly SingleScan _scans = new();
    private readonly DispatcherTimer _applyTimer;
    private readonly Stopwatch _scanStopwatch = new();
    private VolumePickerViewModel? _picker;

    public MainWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name;
        _applyTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ApplyInterval };
        _applyTimer.Tick += ApplyTimer_Tick;

        // Each new view model starts in its own sort order (Size on Disk descending): show its arrow. Deferred, because
        // the DataGrid clears every column's arrow when the new Rows reach its ItemsSource, after this event.
        TreeGrid.DataContextChanged += (_, _) => Dispatcher.BeginInvoke(ShowSortArrow, DispatcherPriority.Loaded);

        Loaded += (_, _) =>
        {
            var scanRootPath = ScanRootArgument.Parse(Environment.GetCommandLineArgs()[1..]);
            if (scanRootPath is null)
            {
                ShowPicker();
            }
            else
            {
                StartScan(scanRootPath);
            }
        };
    }

    private TreeViewModel? ViewModel => DataContext as TreeViewModel;

    protected override void OnClosing(CancelEventArgs e)
    {
        _applyTimer.Stop();
        _scans.Cancel();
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
        Picker.Visibility = Visibility.Collapsed;
        TreePanel.Visibility = Visibility.Visible;
        ScanRootText.Text = root.Path;
        StatusText.Text = "";
        var viewModel = new TreeViewModel();
        DataContext = viewModel;

        // Replacing or abandoning this Scan (a new Scan, Change…, closing) cancels it like the Cancel button.
        ct.Register(viewModel.CancelScan);
        _scanStopwatch.Restart();
        _applyTimer.Start();
        try
        {
            await viewModel.ScanAsync(_scanner, root);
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
