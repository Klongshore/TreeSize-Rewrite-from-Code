using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using SpaceTree.Core;
using SpaceTree.Core.Export;

namespace SpaceTree.App;

internal enum ExportKind
{
    Tree,
    LargestFiles,
    FileTypes,
}

/// <summary>Export to CSV: File > Export… (Ctrl+E), "Export this folder…", and the Export… buttons on the two tabs.</summary>
internal sealed partial class VolumeTabView
{
    /// <summary>Cancels the export in progress; null when none runs. Only the UI thread touches it.</summary>
    private CancellationTokenSource? _exportCancel;

    /// <summary>True when the whole Scan Root can be exported now (File > Export…, Ctrl+E).</summary>
    public bool CanExport => _exportCancel is null && ViewModel is { Tree: not null, IsScanning: false };

    private void CancelExport_Click(object sender, RoutedEventArgs e) => _exportCancel?.Cancel();

    /// <summary>
    /// The whole flow: options (tree exports), Save dialog, a snapshot on the UI thread, then the write on another thread
    /// with progress and Cancel in the status bar. A cancelled or failed export leaves no file behind.
    /// </summary>
    /// <param name="folder">The folder to export for <see cref="ExportKind.Tree"/>; null for the whole Scan Root.</param>
    public async void StartExport(ExportKind kind, Item? folder = null)
    {
        if (_exportCancel is not null || _shownRoot is not { } root)
        {
            return;
        }

        if (ViewModel is not { Tree: { } tree, IsScanning: false })
        {
            StatusText.Text = "Wait for the Scan to finish before exporting.";
            return;
        }

        var prompts = _host.Prompts;
        string path;
        bool foldersOnly = false;
        using (_host.SuspendLiveUpdates())
        {
            if (kind == ExportKind.Tree)
            {
                if (ExportOptionsWindow.Ask(_host.Window) is not { } chosen)
                {
                    return;
                }

                foldersOnly = chosen;
            }

            var dialog = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv",
                DefaultExt = ".csv",
                AddExtension = true,
                FileName = ExportFileName.For(root.Volume, DateTime.Now),
            };
            if (dialog.ShowDialog(_host.Window) != true)
            {
                return;
            }

            path = dialog.FileName;
        }

        // The tree may have changed while the dialogs were open (Live Updates were paused, but a Refresh could run).
        if (!ReferenceEquals(ViewModel?.Tree, tree) || ViewModel is not { IsScanning: false })
        {
            StatusText.Text = "The tree changed while choosing a file; export again.";
            return;
        }

        // Snapshots are taken here: only the UI thread may read an ItemTree.
        Func<TextWriter, IProgress<long>, CancellationToken, Task> write;
        int rowCount;
        switch (kind)
        {
            case ExportKind.LargestFiles:
                var largestRows = TableExports.Snapshot(_vm.LargestFiles.Rows);
                rowCount = largestRows.Count;
                write = (w, p, ct) => CsvExport.WriteLargestFilesAsync(largestRows, w, p, ct);
                break;
            case ExportKind.FileTypes:
                var typeRows = TableExports.Snapshot(_vm.FileTypes.Rows);
                rowCount = typeRows.Count;
                write = (w, p, ct) => CsvExport.WriteFileTypesAsync(typeRows, w, p, ct);
                break;
            case ExportKind.Tree:
                var snapshot = TreeExportSnapshot.Create(folder ?? tree.Root, foldersOnly);
                rowCount = snapshot.Rows.Count;
                write = (w, p, ct) => CsvExport.WriteTreeAsync(snapshot, w, p, ct);
                break;
            default:
                return;
        }

        var cancel = new CancellationTokenSource();
        _exportCancel = cancel;
        ExportProgress.Maximum = Math.Max(rowCount, 1);
        ExportProgress.Value = 0;
        ExportStatusText.Text = $"Exporting {rowCount:N0} rows…";
        ExportStatusItem.Visibility = Visibility.Visible;
        var progress = new Progress<long>(done =>
        {
            ExportProgress.Value = done;
            ExportStatusText.Text = $"Exporting {done:N0} of {rowCount:N0} rows…";
        });

        try
        {
            await Task.Run(async () =>
            {
                await using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
                await write(writer, progress, cancel.Token).ConfigureAwait(false);
            });
            StatusText.Text = $"Exported {rowCount:N0} rows to {Path.GetFileName(path)}";
        }
        catch (OperationCanceledException)
        {
            DeletePartial(path);
            StatusText.Text = "Export cancelled.";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DeletePartial(path);
            prompts.ShowSummary($"Couldn't export to {path}.\n\n{ex.Message}");
        }
        finally
        {
            _exportCancel = null;
            cancel.Dispose();
            ExportStatusItem.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static void DeletePartial(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }
}
