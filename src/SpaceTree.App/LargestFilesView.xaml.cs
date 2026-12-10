using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The Largest Files tab. Its DataContext is a <see cref="LargestFilesViewModel"/>; the window handles Show in tree and the menu.</summary>
public partial class LargestFilesView : UserControl
{
    private LargestFilesViewModel? _viewModel;
    private bool _selectionFromGrid;
    private bool _selectionToGrid;

    public LargestFilesView()
    {
        InitializeComponent();
        CountBox.ItemsSource = LargestFilesViewModel.AvailableCounts;
        CountBox.SelectionChanged += CountBox_SelectionChanged;
        DataContextChanged += (_, e) => Attach(e.NewValue as LargestFilesViewModel);
    }

    /// <summary>Enter or double-click on a row: show that file in the tree.</summary>
    public event EventHandler? ShowInTreeRequested;

    /// <summary>Right-click or Shift+F10 on a row; the point is in device pixels, the flag is true while Shift is held.</summary>
    public event EventHandler<ItemMenuRequestedEventArgs>? ItemMenuRequested;

    /// <summary>The Export… button was clicked.</summary>
    public event EventHandler? ExportRequested;

    private void Export_Click(object sender, RoutedEventArgs e) => ExportRequested?.Invoke(this, EventArgs.Empty);

    private void Attach(LargestFilesViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.SelectedRows.CollectionChanged -= SelectedRows_CollectionChanged;
        }

        _viewModel = viewModel;
        if (viewModel is null)
        {
            return;
        }

        viewModel.SelectedRows.CollectionChanged += SelectedRows_CollectionChanged;
        CountBox.SelectedItem = viewModel.Count;
    }

    private void CountBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_viewModel is { } viewModel && CountBox.SelectedItem is int count)
        {
            viewModel.Count = count;
        }
    }

    /// <summary>Copies the grid's selection to the view model, whole rather than row by row.</summary>
    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectionToGrid || _viewModel is not { } viewModel)
        {
            return;
        }

        _selectionFromGrid = true;
        try
        {
            viewModel.SelectedRows.Clear();
            foreach (var row in Grid.SelectedItems.OfType<LargestFileRow>())
            {
                viewModel.SelectedRows.Add(row);
            }
        }
        finally
        {
            _selectionFromGrid = false;
        }
    }

    /// <summary>A recompute replaced the rows and carried the selection over: show it in the grid.</summary>
    private void SelectedRows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_selectionFromGrid)
        {
            return;
        }

        _selectionToGrid = true;
        try
        {
            Grid.SelectedItems.Clear();
            foreach (var row in _viewModel!.SelectedRows)
            {
                Grid.SelectedItems.Add(row);
            }
        }
        finally
        {
            _selectionToGrid = false;
        }
    }

    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            ShowInTreeRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e.OriginalSource) is not null)
        {
            e.Handled = true;
            ShowInTreeRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private DataGridRow? RowAt(object source) =>
        source is DependencyObject element ? ItemsControl.ContainerFromElement(Grid, element) as DataGridRow : null;

    /// <summary>A right-click selects the row under the cursor first, unless it is already selected.</summary>
    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e.OriginalSource) is { IsSelected: false } row)
        {
            Grid.SelectedItem = row.Item;
        }
    }

    private void Grid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Always ours: the menu is the shared Item menu, shown by the window.
        e.Handled = true;
        if (Grid.SelectedItems.Count == 0)
        {
            return;
        }

        var fromKeyboard = e.CursorLeft < 0 && e.CursorTop < 0;
        Point screen;
        if (fromKeyboard)
        {
            var element = (UIElement?)Grid.ItemContainerGenerator.ContainerFromItem(Grid.CurrentItem ?? Grid.SelectedItem) ?? Grid;
            var height = (element as FrameworkElement)?.ActualHeight ?? 0;
            screen = element.PointToScreen(new Point(0, height));
        }
        else
        {
            screen = Grid.PointToScreen(new Point(e.CursorLeft, e.CursorTop));
        }

        var extended = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        ItemMenuRequested?.Invoke(this, new ItemMenuRequestedEventArgs(screen, extended));
    }
}

/// <summary>Where, and how, the Largest Files list wants its Item menu opened.</summary>
public sealed class ItemMenuRequestedEventArgs(Point screenPoint, bool extended) : EventArgs
{
    /// <summary>In device pixels.</summary>
    public Point ScreenPoint { get; } = screenPoint;

    public bool Extended { get; } = extended;
}
