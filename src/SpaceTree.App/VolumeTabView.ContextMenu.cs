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
internal sealed partial class VolumeTabView : IClipboard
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
            _selectionView.PropertyChanged -= View_PropertyChanged;
            _selectionView.CancelRefreshes();
        }

        if (MenuViewModel is { } oldMenu)
        {
            oldMenu.RefreshCommand.PropertyChanged -= RefreshCommand_PropertyChanged;
        }

        // The old view is detached above: now the tab takes the new Scan Root and tree, and the grid's bindings follow.
        _vm.SwitchTo(root, view);
        view.RefreshScanFor = path => (new WalkScanner(), new ScanRoot(path, root.Volume));
        view.RefreshFailed += (_, message) =>
        {
            if (ReferenceEquals(ViewModel, view))
            {
                StatusText.Text = message;
            }
        };

        // A finished Refresh is part of the Index too: copied here, written on another thread.
        view.FolderRefreshed += (_, _) =>
        {
            if (_host.Launch is { } launch)
            {
                _ = launch.SaveRefreshedAsync(view, root);
            }
        };
        view.SelectedRows.CollectionChanged += SelectedRows_CollectionChanged;
        view.PropertyChanged += View_PropertyChanged;
        _selectionView = view;

        // A new view starts without a Filter.
        _filterTimer.Stop();
        FilterBox.Text = "";
        _vm.FilterText = "";
        var shell = new ShellOperations();
        var prompts = _host.Prompts;
        var permanentDelete = new PermanentDeleteWorkflow(view, shell, prompts);
        var recycle = new RecycleWorkflow(view, shell, prompts, permanentDelete);
        var menu = new ContextMenuViewModel(view, this, recycle, _host.RefreshVolumeFor(root), permanentDelete, folder => StartExport(ExportKind.Tree, folder));
        UseLargestFiles(view, recycle, permanentDelete, root);
        UseFileTypes(view);
        UseTreemap(view, recycle, permanentDelete, root);
        menu.RefreshCommand.PropertyChanged += RefreshCommand_PropertyChanged;
        TreeGrid.ContextMenu.DataContext = menu;

        // The first view doesn't change the tab's View, so the grid's arrow is shown here, after the Rows reach the grid.
        Dispatcher.BeginInvoke(ShowSortArrow, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Show in tree: <see cref="TreeViewModel.ScrollToPath"/> was set, so the row with that path is brought into view.</summary>
    private void View_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The view dropped its Filter by itself (Show in tree of an Item the Filter hid): the box follows.
        if (e.PropertyName == nameof(TreeViewModel.FilterPattern) && sender is TreeViewModel { IsFiltered: false } && FilterBox.Text.Length > 0)
        {
            _filterTimer.Stop();
            FilterBox.Text = "";
        }

        if (e.PropertyName != nameof(TreeViewModel.ScrollToPath) || sender is not TreeViewModel { ScrollToPath: { } path } view)
        {
            return;
        }

        var row = view.Rows.FirstOrDefault(r => r.Item.FullPath == path);
        if (row is not null)
        {
            TreeGrid.UpdateLayout();
            TreeGrid.ScrollIntoView(row);
        }

        view.ScrollToPathHandled();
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
        menuViewModel.ExportFolderCommand.NotifyCanExecuteChanged();
        UIElement placementTarget = TreeGrid;
        if (fromKeyboard)
        {
            if (TreeGrid.ItemContainerGenerator.ContainerFromItem(target) is not DataGridRow container)
            {
                TreeGrid.ScrollIntoView(target);
                TreeGrid.UpdateLayout();
                container = (DataGridRow)TreeGrid.ItemContainerGenerator.ContainerFromItem(target);
            }

            placementTarget = (UIElement?)container ?? TreeGrid;
        }

        menu.PlacementTarget = placementTarget;
        menu.Placement = fromKeyboard ? PlacementMode.Bottom : PlacementMode.MousePoint;

        // The real Windows menu when the selection shares a parent folder; the WPF menu otherwise, or if it can't be built.
        var paths = menuViewModel.TargetItems().Select(i => i.FullPath).ToList();
        if (ShellMenuPolicy.SharedParent(paths) is not null && _host.HwndSource is not null)
        {
            var (x, y) = fromKeyboard
                ? ScreenPointBelow(placementTarget)
                : ShellContextMenu.CursorPosition();
            var extended = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            e.Handled = true;
            // After this event: the Windows menu runs its own message loop, and its commands may open dialogs.
            Dispatcher.BeginInvoke(() => ShowShellMenu(menuViewModel, x, y, extended));
            return;
        }

        if (!fromKeyboard)
        {
            return;
        }

        // Opened by hand, so it appears below the row rather than at the grid's corner.
        e.Handled = true;
        menu.IsOpen = true;
    }

    /// <summary>The screen point (device pixels) at the bottom left of <paramref name="element"/>.</summary>
    private static (int X, int Y) ScreenPointBelow(UIElement element)
    {
        var height = (element as FrameworkElement)?.ActualHeight ?? 0;
        var point = element.PointToScreen(new Point(0, height));
        return ((int)point.X, (int)point.Y);
    }

    /// <summary>
    /// Shows the real Windows menu with the app's own items on top and runs the choice. If the Windows menu can't be
    /// built, the grid's WPF menu opens instead.
    /// </summary>
    private void ShowShellMenu(ContextMenuViewModel menuViewModel, int x, int y, bool extended)
    {
        menuViewModel.Target ??= ViewModel?.SelectedRow;

        // The Windows menu runs its own message loop and has no Opened/Closed events: suspend Live Updates around it.
        using (_host.SuspendLiveUpdates())
        {
            new ItemContextMenu(RefreshAfterShellCommand, TreeGrid.ContextMenu).Show(TreeGrid, menuViewModel, new Point(x, y), extended);
        }
    }

    /// <summary>After a Windows menu command (Rename, a move by an extension, …) the parent folders are Refreshed.</summary>
    private async void RefreshAfterShellCommand(IReadOnlyList<string> paths)
    {
        if (ViewModel is not { } view)
        {
            return;
        }

        // Where a Catch-up keeps the Volume current, it also finds what the command changed: no Walk Scans needed.
        if (_shownRoot is { } root && _host.RefreshVolumeFor(root) is { } refreshVolume)
        {
            await refreshVolume();
            return;
        }

        foreach (var folder in ShellMenuPolicy.RefreshTargets(paths))
        {
            await view.RefreshFolderAsync(folder);
        }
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

    /// <summary>The Delete key Recycles the selection, and Shift+Delete deletes it permanently, each through the same confirmation as its menu item.</summary>
    private void TreeGrid_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && FilterBox.Text.Length > 0)
        {
            e.Handled = true;
            ClearFilterBox();
            return;
        }

        if (e.Key == System.Windows.Input.Key.Delete && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Shift)
        {
            // Handled even when the command can't run, so Shift+Delete never falls through to Recycle.
            e.Handled = true;
            if (MenuViewModel is { } permanent && permanent.PermanentDeleteCommand.CanExecute(null))
            {
                permanent.Target = null;
                permanent.PermanentDeleteCommand.Execute(null);
            }

            return;
        }

        if (e.Key == System.Windows.Input.Key.Delete && MenuViewModel is { } menu && menu.RecycleCommand.CanExecute(null))
        {
            e.Handled = true;
            menu.Target = null;
            menu.RecycleCommand.Execute(null);
        }
    }

    /// <summary>Ctrl+F: moves the focus to the Filter box.</summary>
    public void FocusFilter()
    {
        FilterBox.Focus();
        FilterBox.SelectAll();
    }

    /// <summary>The user typed in the Filter box: apply it once typing pauses.</summary>
    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _vm.FilterText = FilterBox.Text;
        if (_settingFilterFromTab)
        {
            return;
        }

        _filterTimer.Stop();
        _filterTimer.Start();
    }

    private void FilterBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            ClearFilterBox();
        }
    }

    private void ClearFilterBox()
    {
        FilterBox.Text = "";
        ApplyFilterNow();
    }

    /// <summary>Hands the box's text to the view as its Filter; an empty box restores the view from before it.</summary>
    private void ApplyFilterNow()
    {
        _filterTimer.Stop();
        if (ViewModel is not { } view)
        {
            return;
        }

        view.SetFilter(FilterBox.Text);
        if (!view.IsFiltered && view.ScrollToPath is { } path)
        {
            ScrollToTop(view, path);
            view.ScrollToPathHandled();
        }
    }
}
