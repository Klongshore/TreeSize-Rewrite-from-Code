using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;
using SpaceTree.Scanners;

namespace SpaceTree.App;

public partial class MainWindow : Window
{
    private readonly bool _isAdministrator = ScannerChoice.IsAdministrator();
    private readonly IVolumeProvider _volumes = new WindowsVolumeProvider();
    private readonly SingleScan _scans = new();
    private VolumePickerViewModel? _picker;

    public MainWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name;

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

    protected override void OnClosed(EventArgs e)
    {
        _scans.Cancel();
        base.OnClosed(e);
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

    /// <summary>Cancels any running Scan and replaces the tree with a Scan of <paramref name="root"/>.</summary>
    private async void StartScan(ScanRoot root)
    {
        var ct = _scans.Start();
        Picker.Visibility = Visibility.Collapsed;
        TreePanel.Visibility = Visibility.Visible;
        ScanRootText.Text = root.Path;
        DataContext = null;
        StatusText.Text = "Scanning…";
        try
        {
            var tree = await ScanAsync(root, ct);
            if (!ct.IsCancellationRequested)
            {
                DataContext = tree;
            }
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

    /// <summary>Scans the Scan Root (Fast Scan or Walk Scan, see ScannerChoice) and builds its tree in the background; the view model is created on the UI thread.</summary>
    /// <returns>The tree, or null when the Scan was cancelled.</returns>
    private async Task<TreeViewModel?> ScanAsync(ScanRoot root, CancellationToken ct)
    {
        var sink = new ConcurrentQueueItemSink();
        var stopwatch = Stopwatch.StartNew();
        // Fast Scan when running as administrator on NTFS, otherwise Walk Scan (#29 moves this choice into Core).
        var scanner = ScannerChoice.For(root.Volume, _isAdministrator);
        var outcome = await scanner.ScanAsync(root, sink, progress: null, ct);
        if (!outcome.Completed || ct.IsCancellationRequested)
        {
            return null;
        }

        var (tree, count) = await Task.Run(() =>
        {
            // The tree is single-threaded: only this task touches it until it is handed to the UI thread.
            var builder = new ItemTreeBuilder();
            var added = 0;
            while (!ct.IsCancellationRequested && sink.Records.TryDequeue(out var record))
            {
                builder.Add(record);
                added++;
            }

            return (builder.Build(), added);
        });

        if (ct.IsCancellationRequested)
        {
            return null;
        }

        stopwatch.Stop();
        StatusText.Text = string.Format(
            CultureInfo.CurrentCulture, "{0:N0} Items, scanned in {1:F1} s", count, stopwatch.Elapsed.TotalSeconds);
        return new TreeViewModel(tree);
    }

    private void ExpandToggle_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not TreeViewModel tree || sender is not FrameworkElement { DataContext: RowViewModel row })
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
