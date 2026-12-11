using System.Windows.Controls;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The Treemap tab in the right-hand pane.</summary>
internal sealed partial class VolumeTabView
{
    private readonly TreemapView _treemapView = new();
    private TreemapViewModel? _wiredTreemap;
    private ItemMenuViewModel? _treemapMenu;

    private void InitializeTreemapTab()
    {
        ViewPane.Items.Add(new TabItem { Header = "Treemap", Tag = PaneTab.Treemap, Content = _treemapView });
        _host.Pane.AddTab(PaneTab.Treemap);
        _treemapView.ItemMenuRequested += TreemapView_ItemMenuRequested;
    }

    /// <summary>A new tree is shown: the tab lays it out.</summary>
    private void UseTreemap(TreeViewModel view, RecycleWorkflow recycle, PermanentDeleteWorkflow permanentDelete, ScanRoot root)
    {
        if (_wiredTreemap is { } old)
        {
            old.FilterApplied -= FileTypes_FilterApplied;
        }

        var treemap = _vm.Treemap;
        treemap.FilterApplied += FileTypes_FilterApplied;
        _wiredTreemap = treemap;
        _treemapMenu = new ItemMenuViewModel(treemap, view, this, recycle, _host.RefreshVolumeFor(root), isTree: false, permanentDelete);
        _treemapView.DataContext = treemap;
        SyncTreemapActive();
    }

    private void TreemapView_ItemMenuRequested(object? sender, ItemMenuRequestedEventArgs e)
    {
        if (_treemapMenu is not { } menu)
        {
            return;
        }

        // After this event: the Windows menu runs its own message loop, and its commands may open dialogs.
        Dispatcher.BeginInvoke(() =>
        {
            using (_host.SuspendLiveUpdates())
            {
                new ItemContextMenu(RefreshAfterShellCommand).Show(_treemapView, menu, e.ScreenPoint, e.Extended);
            }

            // Show in tree from the Windows menu ran the command without a view handler: the tree now has the Item selected.
            if (menu.TargetItems() is [var item] && ViewModel?.SelectedRow?.Item == item)
            {
                TreeGrid.Focus();
            }
        });
    }

    private void SyncTreemapActive()
    {
        _vm.Treemap.IsActive = _host.Pane.IsVisible && _vm.PaneTab == PaneTab.Treemap;
    }
}
