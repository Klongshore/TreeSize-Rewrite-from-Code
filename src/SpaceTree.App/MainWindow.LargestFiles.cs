using System.Windows.Controls;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The Largest Files tab in the right-hand pane.</summary>
public partial class MainWindow
{
    private readonly LargestFilesView _largestFilesView = new();
    private LargestFilesViewModel? _largestFiles;
    private ItemMenuViewModel? _largestFilesMenu;

    /// <summary>Registers the tab and keeps the pane's selected tab, the TabControl and <see cref="LargestFilesViewModel.IsActive"/> in step.</summary>
    private void InitializeLargestFilesTab()
    {
        _largestFilesView.ShowInTreeRequested += (_, _) => ShowLargestFileInTree();
        _largestFilesView.ItemMenuRequested += LargestFilesView_ItemMenuRequested;
        _largestFilesView.ExportRequested += (_, _) => StartExport(ExportKind.LargestFiles);
        ViewPane.Items.Add(new TabItem { Header = "Largest Files", Tag = PaneTab.LargestFiles, Content = _largestFilesView });
        _pane.AddTab(PaneTab.LargestFiles);

        ViewPane.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, ViewPane) && ViewPane.SelectedItem is TabItem { Tag: PaneTab tab })
            {
                _pane.SelectedTab = tab;
            }
        };
        _pane.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ViewPaneViewModel.SelectedTab) or nameof(ViewPaneViewModel.IsVisible))
            {
                SyncLargestFilesTab();
            }
        };
        SyncLargestFilesTab();
    }

    private void SyncLargestFilesTab()
    {
        var item = ViewPane.Items.OfType<TabItem>().FirstOrDefault(t => t.Tag is PaneTab tab && tab == _pane.SelectedTab);
        if (item is not null && !ReferenceEquals(ViewPane.SelectedItem, item))
        {
            ViewPane.SelectedItem = item;
        }

        if (_largestFiles is { } largest)
        {
            largest.IsActive = _pane.IsVisible && _pane.SelectedTab == PaneTab.LargestFiles;
        }

        SyncFileTypesActive();
    }

    /// <summary>A new tree is shown: the tab lists its files, with the menu acting on its own selection.</summary>
    private void UseLargestFiles(TreeViewModel view, RecycleWorkflow recycle, PermanentDeleteWorkflow permanentDelete, ScanRoot root)
    {
        _largestFiles?.Dispose();
        var largest = new LargestFilesViewModel(view, TimeProvider.System, _pane.LargestFilesCount, count => _pane.LargestFilesCount = count);
        _largestFiles = largest;
        _largestFilesMenu = new ItemMenuViewModel(largest, view, this, recycle, RefreshVolumeFor(root), isTree: false, permanentDelete);
        _largestFilesView.DataContext = largest;
        SyncLargestFilesTab();
    }

    /// <summary>Enter or double-click: shows the selected file in the tree and moves the focus there.</summary>
    private void ShowLargestFileInTree()
    {
        if (_largestFilesMenu is not { } menu || !menu.ShowInTreeCommand.CanExecute(null))
        {
            return;
        }

        menu.ShowInTreeCommand.Execute(null);
        Dispatcher.BeginInvoke(() => TreeGrid.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void LargestFilesView_ItemMenuRequested(object? sender, ItemMenuRequestedEventArgs e)
    {
        if (_largestFilesMenu is not { } menu)
        {
            return;
        }

        // After this event: the Windows menu runs its own message loop, and its commands may open dialogs.
        Dispatcher.BeginInvoke(() =>
        {
            using (SuspendLiveUpdatesScope())
            {
                new ItemContextMenu(RefreshAfterShellCommand).Show(_largestFilesView, menu, e.ScreenPoint, e.Extended);
            }

            // Show in tree from the Windows menu ran the command without the view's own handler: the tree now has the file selected.
            if (menu.TargetItems() is [var item] && ViewModel?.SelectedRow?.Item == item)
            {
                TreeGrid.Focus();
            }
        });
    }
}
