using System.Windows.Controls;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The Treemap tab in the right-hand pane.</summary>
public partial class MainWindow
{
    private readonly TreemapView _treemapView = new();
    private TreemapViewModel? _treemap;
    private ItemMenuViewModel? _treemapMenu;

    private void InitializeTreemapTab()
    {
        ViewPane.Items.Add(new TabItem { Header = "Treemap", Tag = PaneTab.Treemap, Content = _treemapView });
        _pane.AddTab(PaneTab.Treemap);
        _treemapView.ItemMenuRequested += TreemapView_ItemMenuRequested;
    }

    /// <summary>A new tree is shown: the tab lays it out.</summary>
    private void UseTreemap(TreeViewModel view, RecycleWorkflow recycle, PermanentDeleteWorkflow permanentDelete, ScanRoot root)
    {
        if (_treemap is { } old)
        {
            old.FilterApplied -= FileTypes_FilterApplied;
            old.Dispose();
        }

        var treemap = new TreemapViewModel(view, TimeProvider.System);
        treemap.FilterApplied += FileTypes_FilterApplied;
        _treemap = treemap;
        _treemapMenu = new ItemMenuViewModel(treemap, view, this, recycle, RefreshVolumeFor(root), isTree: false, permanentDelete);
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
            using (SuspendLiveUpdatesScope())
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
        if (_treemap is { } treemap)
        {
            treemap.IsActive = _pane.IsVisible && _pane.SelectedTab == PaneTab.Treemap;
        }
    }
}
