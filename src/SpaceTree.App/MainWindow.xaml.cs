using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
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
    private readonly DispatcherTimer _applyTimer;
    private readonly Stopwatch _scanStopwatch = new();

    public MainWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name;
        _applyTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ApplyInterval };
        _applyTimer.Tick += ApplyTimer_Tick;
    }

    private TreeViewModel? ViewModel => DataContext as TreeViewModel;

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to scan" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        ChooseFolderButton.IsEnabled = false;
        StatusText.Text = "";
        var viewModel = new TreeViewModel();
        DataContext = viewModel;

        // The Volume picker (#7) fills in real Volume details; a folder Scan only needs the path for now.
        var folder = dialog.FolderName;
        var volume = new VolumeInfo(Path.GetPathRoot(folder) ?? folder, "", "", VolumeKind.Unknown, 0, 0, "");
        _scanStopwatch.Restart();
        _applyTimer.Start();
        try
        {
            await viewModel.ScanAsync(_scanner, new ScanRoot(folder, volume));
        }
        catch (Exception ex)
        {
            StatusText.Text = "Scan failed: " + ex.Message;
        }
        finally
        {
            ChooseFolderButton.IsEnabled = true;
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

    protected override void OnClosing(CancelEventArgs e)
    {
        _applyTimer.Stop();
        ViewModel?.CancelScan();
        base.OnClosing(e);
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
