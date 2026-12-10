using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;
using SpaceTree.Scanners;

namespace SpaceTree.App;

/// <summary>Multi-select and the app's own right-click menu: Refresh, Copy path and Recycle….</summary>
public partial class MainWindow : IClipboard
{
    /// <summary>The view whose <see cref="TreeViewModel.SelectedRows"/> the grid's selection is mirrored to.</summary>
    private TreeViewModel? _selectionView;

    /// <summary>True while the grid's selection is copied to the view model, so the change isn't copied back.</summary>
    private bool _selectionFromGrid;

    /// <summary>True while the view model's selection is copied to the grid, so the change isn't copied back.</summary>
    private bool _selectionToGrid;

    /// <summary>The row last right-clicked; null when the click wasn't on a row.</summary>
    private RowViewModel? _rightClickedRow;

    private ContextMenuViewModel? MenuViewModel => TreeGrid.ContextMenu.DataContext as ContextMenuViewModel;

    /// <summary>
    /// Shows <paramref name="view"/> in the grid, with Refresh Walk Scanning folders of <paramref name="root"/>'s Volume
    /// and the selection kept in step with <see cref="TreeViewModel.SelectedRows"/>.
    /// </summary>
    private void UseView(TreeViewModel view, ScanRoot root)
    {
        if (_selectionView is not null)
        {
            _selectionView.SelectedRows.CollectionChanged -= SelectedRows_CollectionChanged;
            _selectionView.CancelRefreshes();
        }

        if (MenuViewModel is { } oldMenu)
        {
            oldMenu.RefreshCommand.PropertyChanged -= RefreshCommand_PropertyChanged;
        }

        view.RefreshScanFor = path => (new WalkScanner(), new ScanRoot(path, root.Volume));
        view.SelectedRows.CollectionChanged += SelectedRows_CollectionChanged;
        _selectionView = view;
        var menu = new ContextMenuViewModel(view, this, new RecycleWorkflow(view, new ShellOperations(), new UserPrompts(this)), RefreshVolumeFor(root));
        menu.RefreshCommand.PropertyChanged += RefreshCommand_PropertyChanged;
        TreeGrid.ContextMenu.DataContext = menu;
        DataContext = view;
    }

    /// <summary>Copies the grid's selection (Ctrl/Shift-click) to the view model.</summary>
    private void TreeGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectionToGrid || !ReferenceEquals(e.OriginalSource, TreeGrid) || ViewModel is not { } view)
        {
            return;
        }

        // Copied whole rather than item by item: searching the collection for each of thousands of rows (Ctrl+A) is too slow.
        _selectionFromGrid = true;
        try
        {
            view.SelectedRows.Clear();
            foreach (var row in TreeGrid.SelectedItems.OfType<RowViewModel>())
            {
                view.SelectedRows.Add(row);
            }
        }
        finally
        {
            _selectionFromGrid = false;
        }
    }

    /// <summary>Copies a selection the view model restored (after a Refresh or a tree swap) to the grid.</summary>
    private void SelectedRows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_selectionFromGrid)
        {
            return;
        }

        _selectionToGrid = true;
        try
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                TreeGrid.SelectedItems.Clear();
                return;
            }

            foreach (var row in e.OldItems?.OfType<RowViewModel>() ?? [])
            {
                TreeGrid.SelectedItems.Remove(row);
            }

            foreach (var row in e.NewItems?.OfType<RowViewModel>() ?? [])
            {
                if (!TreeGrid.SelectedItems.Contains(row))
                {
                    TreeGrid.SelectedItems.Add(row);
                }
            }
        }
        finally
        {
            _selectionToGrid = false;
        }
    }

    /// <summary>A right-click selects the row under the cursor first, unless it is already among the selected rows.</summary>
    private void TreeGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var container = ItemsControl.ContainerFromElement(TreeGrid, (DependencyObject)e.OriginalSource) as DataGridRow;
        _rightClickedRow = container?.Item as RowViewModel;
        if (container is null || _rightClickedRow is null || container.IsSelected)
        {
            return;
        }

        TreeGrid.SelectedItem = _rightClickedRow;
        TreeGrid.CurrentCell = new DataGridCellInfo(_rightClickedRow, TreeGrid.Columns[0]);
    }

    /// <summary>
    /// Opens the menu for the right-clicked row, or, from Shift+F10 or the Menu key, at the current row. Nothing opens
    /// over empty space or the headers.
    /// </summary>
    private void TreeGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = TreeGrid.ContextMenu;
        var fromKeyboard = e.CursorLeft < 0 && e.CursorTop < 0;
        // From the keyboard, the focused row if it is selected (Ctrl+arrows move focus without selecting), so Refresh and
        // Copy path act on the same rows.
        var target = !fromKeyboard ? _rightClickedRow
            : TreeGrid.CurrentItem is RowViewModel current && TreeGrid.SelectedItems.Contains(current) ? current
            : ViewModel?.SelectedRow;
        if (target is null || MenuViewModel is not { } menuViewModel)
        {
            e.Handled = true;
            return;
        }

        menuViewModel.Target = target;
        if (!fromKeyboard)
        {
            menu.PlacementTarget = TreeGrid;
            menu.Placement = PlacementMode.MousePoint;
            return;
        }

        if (TreeGrid.ItemContainerGenerator.ContainerFromItem(target) is not DataGridRow container)
        {
            TreeGrid.ScrollIntoView(target);
            TreeGrid.UpdateLayout();
            container = (DataGridRow)TreeGrid.ItemContainerGenerator.ContainerFromItem(target);
        }

        // Opened by hand, so it appears below the row rather than at the grid's corner.
        e.Handled = true;
        menu.PlacementTarget = (UIElement?)container ?? TreeGrid;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>After a Refresh the rows are rebuilt: scroll back to the row that was at the top.</summary>
    private void RefreshCommand_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IAsyncRelayCommand.IsRunning)
            && sender is IAsyncRelayCommand { IsRunning: false }
            && ViewModel is { ScrollToPath: { } path } view)
        {
            ScrollToTop(view, path);
        }
    }

    /// <summary>Copy path: the clipboard can be held open by another program, which is reported rather than thrown.</summary>
    void IClipboard.SetText(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException ex)
        {
            StatusText.Text = "Couldn't copy the path: " + ex.Message;
        }
    }

    /// <summary>The Delete key Recycles the selection, through the same confirmation as the menu item.</summary>
    private void TreeGrid_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Delete && MenuViewModel is { } menu && menu.RecycleCommand.CanExecute(null))
        {
            e.Handled = true;
            menu.Target = null;
            menu.RecycleCommand.Execute(null);
        }
    }
}
