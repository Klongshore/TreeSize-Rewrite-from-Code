using System.Windows;
using System.Windows.Interop;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>What a <see cref="VolumeTabView"/> needs from the window that hosts it: the window itself and the app-wide services.</summary>
internal interface ITabHost
{
    /// <summary>The owner of dialogs the tab opens.</summary>
    Window Window { get; }

    /// <summary>The window's handle source, for the Windows menu; null before the window is shown.</summary>
    HwndSource? HwndSource { get; }

    UserPrompts Prompts { get; }

    /// <summary>Runs Scans one at a time across all tabs.</summary>
    ScanQueue ScanQueue { get; }

    ScanCoordinator Coordinator { get; }

    /// <summary>Null until launch has opened the Index folder, and for good if it couldn't: Scans then aren't saved.</summary>
    LaunchCoordinator? Launch { get; }

    /// <summary>Null until launch has opened the Index folder.</summary>
    CatchUpCoordinator? CatchUp { get; }

    CatchUpGate CatchUpGate { get; }

    LiveUpdates LiveUpdates { get; }

    /// <summary>The right-hand pane's app-wide state: open or closed, width, remembered tab.</summary>
    ViewPaneViewModel Pane { get; }

    /// <summary>Suspends Live Updates until the returned value is disposed; nested suspends are counted.</summary>
    IDisposable SuspendLiveUpdates();

    /// <summary>What Refresh does on a Volume a Catch-up keeps current: catch up the whole Volume. Null elsewhere (a folder Walk Scan).</summary>
    Func<Task>? RefreshVolumeFor(ScanRoot root);

    /// <summary>A tab now shows another Scan Root: Live Updates follow the selected tab's Volume.</summary>
    void RootShown();

    /// <summary>Selects the "+" tab, which shows the Volume picker.</summary>
    void ShowPicker();

    /// <summary>Relaunches elevated with <paramref name="root"/> and closes the window.</summary>
    void RestartAsAdministrator(ScanRoot root);
}
