using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The File Types tab. Its DataContext is a <see cref="FileTypesViewModel"/>; Enter or a double-click filters the tree.</summary>
public partial class FileTypesView : UserControl
{
    private FileTypesViewModel? _viewModel;
    private string? _selectedKey;
    private bool _refilling;

    public FileTypesView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => Attach(e.NewValue as FileTypesViewModel);
        Grid.SelectionChanged += (_, _) =>
        {
            if (!_refilling)
            {
                _selectedKey = (Grid.SelectedItem as FileTypeRow)?.Key;
            }
        };
    }

    /// <summary>The Export… button was clicked.</summary>
    public event EventHandler? ExportRequested;

    private void Export_Click(object sender, RoutedEventArgs e) => ExportRequested?.Invoke(this, EventArgs.Empty);

    private void Attach(FileTypesViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.Rows.CollectionChanged -= Rows_CollectionChanged;
        }

        _viewModel = viewModel;
        _selectedKey = null;
        if (viewModel is not null)
        {
            viewModel.Rows.CollectionChanged += Rows_CollectionChanged;
        }
    }

    /// <summary>A recompute refills the rows in place (Clear, then Add each): the selected File Type is selected again afterwards.</summary>
    private void Rows_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
        {
            _refilling = true;
            Dispatcher.BeginInvoke(RestoreSelection, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void RestoreSelection()
    {
        try
        {
            if (_selectedKey is { } key && _viewModel?.Rows.FirstOrDefault(r => r.Key == key) is { } row)
            {
                Grid.SelectedItem = row;
            }
        }
        finally
        {
            _refilling = false;
        }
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
