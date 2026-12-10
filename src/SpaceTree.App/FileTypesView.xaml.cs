using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The File Types tab. Its DataContext is a <see cref="FileTypesViewModel"/>; Enter or a double-click filters the tree.</summary>
public partial class FileTypesView : UserControl
{
    public FileTypesView()
    {
        InitializeComponent();
    }

    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            ApplyFilter();
        }
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject element && ItemsControl.ContainerFromElement(Grid, element) is DataGridRow)
        {
            e.Handled = true;
            ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        if (DataContext is FileTypesViewModel viewModel && Grid.SelectedItem is FileTypeRow row && viewModel.ApplyFilterCommand.CanExecute(row))
        {
            viewModel.ApplyFilterCommand.Execute(row);
        }
    }
}
