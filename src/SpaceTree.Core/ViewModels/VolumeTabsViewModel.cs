using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>
/// The tabs along the top of the window: one <see cref="VolumeTabViewModel"/> per Volume (ADR 0004). Opening a Scan Root on a
/// Volume that already has a tab switches that tab instead of adding a second one. Use from the UI thread.
/// </summary>
public sealed class VolumeTabsViewModel : ObservableObject
{
    private readonly ViewPaneViewModel? _pane;
    private readonly ScanQueue? _queue;
    private VolumeTabViewModel? _selectedTab;

    /// <param name="pane">The app-wide pane each new tab takes its remembered pane tab from. Null in tests.</param>
    /// <param name="queue">The Scan queue shared by all tabs. Null in tests.</param>
    public VolumeTabsViewModel(ViewPaneViewModel? pane = null, ScanQueue? queue = null)
    {
        _pane = pane;
        _queue = queue;
    }

    public ObservableCollection<VolumeTabViewModel> Tabs { get; } = [];

    /// <summary>The tab shown; null when no tab is open (the picker shows instead).</summary>
    public VolumeTabViewModel? SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetProperty(ref _selectedTab, value))
            {
                TabsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Raised after <see cref="Open"/>, <see cref="Close"/> and every change of <see cref="SelectedTab"/>.</summary>
    public event EventHandler? TabsChanged;

    /// <summary>Raised by <see cref="Close"/> before the tab is removed, so the app can cancel what the tab runs.</summary>
    public event EventHandler<VolumeTabViewModel>? TabClosing;

    /// <summary>
    /// Shows <paramref name="root"/> in the tab of its Volume (matched by exact <see cref="VolumeTabViewModel.IndexKey"/>),
    /// adding a tab at the end when the Volume has none, and selects it.
    /// </summary>
    /// <param name="createView">Makes the tree the tab shows for <paramref name="root"/>; called once.</param>
    public VolumeTabViewModel Open(ScanRoot root, Func<ScanRoot, TreeViewModel> createView)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(createView);
        return Open(root, createView(root));
    }

    /// <summary>As <see cref="Open(ScanRoot, Func{ScanRoot, TreeViewModel})"/>, for a tree that is already loaded (a restored Index).</summary>
    public VolumeTabViewModel Open(ScanRoot root, TreeViewModel view)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(view);
        var tab = Tabs.FirstOrDefault(t => string.Equals(t.IndexKey, root.Volume.IndexKey, StringComparison.Ordinal));
        if (tab is null)
        {
            tab = new VolumeTabViewModel(root, view, _pane, queue: _queue);
            Tabs.Add(tab);
        }
        else
        {
            tab.SwitchTo(root, view);
        }

        if (!ReferenceEquals(_selectedTab, tab))
        {
            SelectedTab = tab; // raises TabsChanged
        }
        else
        {
            TabsChanged?.Invoke(this, EventArgs.Empty);
        }

        return tab;
    }

    /// <summary>Closes <paramref name="tab"/>; if it was selected, selects its right neighbour, else its left, else nothing.</summary>
    public void Close(VolumeTabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        TabClosing?.Invoke(this, tab);
        Tabs.RemoveAt(index);
        tab.Dispose();
        if (ReferenceEquals(_selectedTab, tab))
        {
            SelectedTab = index < Tabs.Count ? Tabs[index] : index > 0 ? Tabs[index - 1] : null;
        }
        else
        {
            TabsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// "Scan all local Volumes": opens or switches a tab for every fixed Volume, in drive-letter order, and starts a Scan in it.
    /// A tab that is already scanning or queued is left alone.
    /// </summary>
    /// <param name="volumes">The ready Volumes; only <see cref="VolumeKind.Fixed"/> ones are used.</param>
    /// <param name="createView">Makes the tree a tab shows for a Scan Root.</param>
    /// <param name="startScan">Starts the Scan of a Scan Root in its tab (which queues it).</param>
    public void ScanAllLocal(IReadOnlyList<VolumeInfo> volumes, Func<ScanRoot, TreeViewModel> createView, Action<VolumeTabViewModel, ScanRoot> startScan)
    {
        ArgumentNullException.ThrowIfNull(volumes);
        ArgumentNullException.ThrowIfNull(createView);
        ArgumentNullException.ThrowIfNull(startScan);
        foreach (var volume in volumes.Where(v => v.Kind == VolumeKind.Fixed).OrderBy(v => v.RootPath, StringComparer.OrdinalIgnoreCase))
        {
            var existing = Tabs.FirstOrDefault(t => string.Equals(t.IndexKey, volume.IndexKey, StringComparison.Ordinal));
            if (existing is not null && (existing.IsScanning || _queue?.PositionOf(existing) >= 0))
            {
                continue;
            }

            var root = new ScanRoot(volume.RootPath, volume);
            startScan(Open(root, createView), root);
        }
    }
}
