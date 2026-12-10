using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;
using SpaceTree.Scanners;

namespace SpaceTree.App;

public partial class MainWindow : Window
{
    private readonly IScanner _scanner = new WalkScanner();

    public MainWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name;
    }

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to scan" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        ChooseFolderButton.IsEnabled = false;
        DataContext = null;
        StatusText.Text = "Scanning…";
        try
        {
            DataContext = await ScanAsync(dialog.FolderName);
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

    /// <summary>Walk Scans the folder and builds its tree in the background; the view model is created on the UI thread.</summary>
    private async Task<TreeViewModel?> ScanAsync(string folder)
    {
        // The Volume picker (#7) fills in real Volume details; a folder Scan only needs the path for now.
        var volume = new VolumeInfo(Path.GetPathRoot(folder) ?? folder, "", "", VolumeKind.Unknown, 0, 0, "");
        var sink = new ConcurrentQueueItemSink();
        var stopwatch = Stopwatch.StartNew();
        var outcome = await _scanner.ScanAsync(new ScanRoot(folder, volume), sink, progress: null, CancellationToken.None);
        if (!outcome.Completed)
        {
            StatusText.Text = "Scan cancelled";
            return null;
        }

        var (tree, count) = await Task.Run(() =>
        {
            // The tree is single-threaded: only this task touches it until it is handed to the UI thread.
            var builder = new ItemTreeBuilder();
            var added = 0;
            while (sink.Records.TryDequeue(out var record))
            {
                builder.Add(record);
                added++;
            }

            return (builder.Build(), added);
        });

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
