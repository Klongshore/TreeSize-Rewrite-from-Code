using System.Windows.Controls;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The Treemap tab in the right-hand pane.</summary>
public partial class MainWindow
{
    private readonly TreemapView _treemapView = new();
    private TreemapViewModel? _treemap;

    private void InitializeTreemapTab()
    {
        ViewPane.Items.Add(new TabItem { Header = "Treemap", Tag = PaneTab.Treemap, Content = _treemapView });
        _pane.AddTab(PaneTab.Treemap);
    }

    /// <summary>A new tree is shown: the tab lays it out.</summary>
    private void UseTreemap(TreeViewModel view)
    {
        _treemap?.Dispose();
        var treemap = new TreemapViewModel(view, TimeProvider.System);
        _treemap = treemap;
        _treemapView.DataContext = treemap;
        SyncTreemapActive();
    }

    private void SyncTreemapActive()
    {
        if (_treemap is { } treemap)
        {
            treemap.IsActive = _pane.IsVisible && _pane.SelectedTab == PaneTab.Treemap;
        }
    }
}
