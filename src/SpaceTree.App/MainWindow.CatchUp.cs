using System.Windows;
using SpaceTree.Core;

namespace SpaceTree.App;

/// <summary>
/// Catch-up from the NTFS change journal (NTFS as administrator only): when the window regains focus, and on Refresh, which
/// then catches up the whole Volume. At launch it replaces the background Walk Scan; see <c>ShowStale</c>.
/// </summary>
public partial class MainWindow
{
    private readonly CatchUpGate _catchUpGate = new(TimeProvider.System);

    /// <summary>Null until launch has opened the Index folder.</summary>
    private CatchUpCoordinator? _catchUp;

    /// <summary>The Scan Root of the tree shown.</summary>
    private ScanRoot? _shownRoot;

    /// <summary>The window regained focus: catch up, at most once every 5 seconds.</summary>
    private void MainWindow_Activated(object? sender, EventArgs e) => _ = RunCatchUpAsync(throttled: true);

    /// <summary>What Refresh does on a Volume a Catch-up keeps current: catch up the whole Volume. Null elsewhere (a folder Walk Scan).</summary>
    private Func<Task>? RefreshVolumeFor(ScanRoot root) =>
        _catchUp is { } catchUp && catchUp.IsAvailableFor(root.Volume) ? () => RunCatchUpAsync(throttled: false) : null;

    /// <summary>
    /// Brings the tree shown up to date from the change journal, silently falling back to a full Fast Scan when the journal can't
    /// be used. Does nothing while a Scan or another Catch-up runs, or when the Volume isn't NTFS or the app isn't administrator.
    /// </summary>
    private async Task RunCatchUpAsync(bool throttled)
    {
        if (_catchUp is not { } catchUp || _shownRoot is not { } root || ViewModel is not { Tree: not null, IsScanning: false } view
            || !catchUp.IsAvailableFor(root.Volume) || !_catchUpGate.TryBegin(throttled))
        {
            return;
        }

        try
        {
            // A new Scan, Change… or closing cancels the Catch-up, as it does a background Scan.
            var ct = _scans.Start();
            var outcome = await catchUp.RunAsync(view, root, ct);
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
            _catchUpGate.End();
        }
    }
}
