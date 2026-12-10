using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The Treemap tab: a breadcrumb, the boxes and the legend. Its DataContext is a <see cref="TreemapViewModel"/>.</summary>
public partial class TreemapView : UserControl
{
    public TreemapView()
    {
        InitializeComponent();
        Surface.ItemMenuRequested += (_, e) => ItemMenuRequested?.Invoke(this, e);
    }

    /// <summary>Right-click on a box; the view model's RightClickedBox is set.</summary>
    public event EventHandler<ItemMenuRequestedEventArgs>? ItemMenuRequested;

    private void Crumb_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is TreemapViewModel viewModel && ((FrameworkElement)sender).DataContext is Item crumb)
        {
            viewModel.ZoomTo(crumb);
        }
    }

    private void Legend_Click(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is TreemapViewModel viewModel && ((FrameworkElement)sender).DataContext is TreemapLegendRow row)
        {
            viewModel.LegendClick(row.Key);
        }
    }
}
