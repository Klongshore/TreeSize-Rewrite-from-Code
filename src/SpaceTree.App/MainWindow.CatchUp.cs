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

    /// <summary>Live Updates: repeats a Catch-up every 2 seconds while the window is active. Set up in the constructor.</summary>
    private LiveUpdates _liveUpdates = null!;

    /// <summary>How many menus and dialogs are open; Live Updates are suspended while it is above zero.</summary>
    private int _liveSuspensions;

    /// <summary>Null until launch has opened the Index folder.</summary>
    private CatchUpCoordinator? _catchUp;

    /// <summary>The Scan Root of the tree shown.</summary>
    private ScanRoot? _shownRoot;

    /// <summary>The window regained focus: catch up, at most once every 5 seconds.</summary>
    private void MainWindow_Activated(object? sender, EventArgs e)
    {
        _liveUpdates.IsWindowActive = true;
        _ = RunCatchUpAsync(throttled: true);
    }

    private void MainWindow_Deactivated(object? sender, EventArgs e) => _liveUpdates.IsWindowActive = false;

    /// <summary>Creates Live Updates from the saved setting and connects it to the View menu and the status bar.</summary>
    private void InitializeLiveUpdates()
    {
        _liveUpdates = new LiveUpdates(
            TimeProvider.System,
            RunLiveCatchUpAsync,
            TimeSpan.FromSeconds(2),
            _settingsStore.Load(),
            settings => SaveLiveUpdatesSetting(settings.LiveUpdates));
        LiveUpdatesMenuItem.DataContext = _liveUpdates;
        _liveUpdates.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LiveUpdates.IsTicking))
            {
                LiveIndicator.Visibility = _liveUpdates.IsTicking ? Visibility.Visible : Visibility.Collapsed;
            }
        };
        UpdateLiveUpdatesAvailability();
        Deactivated += MainWindow_Deactivated;
        Closed += (_, _) => _liveUpdates.Dispose();
        HookGridContextMenu();
    }

    /// <summary>A tick runs on a timer thread: the Catch-up itself runs on the UI thread, where the tree may be changed.</summary>
    private async Task RunLiveCatchUpAsync()
    {
        // A menu may have opened, or the window lost focus, between the timer firing and this running: look again here.
        var catchUp = await Dispatcher.InvokeAsync(() => _liveUpdates.IsTicking ? RunCatchUpAsync(throttled: false) : Task.CompletedTask);
        await catchUp;
    }

    /// <summary>Live Updates work wherever a Catch-up does: on the Scan Root's Volume when it is NTFS and the app is administrator.</summary>
    private void UpdateLiveUpdatesAvailability()
    {
        _liveUpdates.IsAvailable = _catchUp is { } catchUp && _shownRoot is { } root && catchUp.IsAvailableFor(root.Volume);
        LiveUpdatesMenuItem.ToolTip = _liveUpdates.IsAvailable ? null : "Needs an NTFS drive and administrator rights";
    }

    /// <summary>The WPF right-click menu of the grid is open: no tick may change the tree under it.</summary>
    private void HookGridContextMenu()
    {
        TreeGrid.ContextMenu.Opened += (_, _) => SuspendLiveUpdates();
        TreeGrid.ContextMenu.Closed += (_, _) => ResumeLiveUpdates();
    }

    private void SuspendLiveUpdates() => _liveUpdates.IsSuspended = ++_liveSuspensions > 0;

    private void ResumeLiveUpdates() => _liveUpdates.IsSuspended = (_liveSuspensions = Math.Max(0, _liveSuspensions - 1)) > 0;

    /// <summary>Suspends Live Updates until the returned value is disposed; nested suspends are counted.</summary>
    private IDisposable SuspendLiveUpdatesScope()
    {
        SuspendLiveUpdates();
        return new LiveSuspension(this);
    }

    private sealed class LiveSuspension(MainWindow window) : IDisposable
    {
        private MainWindow? _window = window;

        public void Dispose()
        {
            _window?.ResumeLiveUpdates();
            _window = null;
        }
    }

    /// <summary>Saves the Live Updates choice without overwriting the pane's settings, which another object saves.</summary>
    private void SaveLiveUpdatesSetting(bool enabled) => SaveSettings(_settingsStore.Load() with { LiveUpdates = enabled });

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
