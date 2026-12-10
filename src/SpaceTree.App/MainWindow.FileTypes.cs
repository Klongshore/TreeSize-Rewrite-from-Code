using System.Windows.Controls;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.App;

/// <summary>The File Types tab in the right-hand pane.</summary>
public partial class MainWindow
{
    private readonly FileTypesView _fileTypesView = new();
    private FileTypesViewModel? _fileTypes;

    /// <summary>True while the Filter box is set from the tab: the tree is filtered already, so the debounce must not run.</summary>
    private bool _settingFilterFromTab;

    private void InitializeFileTypesTab()
    {
        _fileTypesView.ExportRequested += (_, _) => StartExport(ExportKind.FileTypes);
        ViewPane.Items.Add(new TabItem { Header = "File Types", Tag = PaneTab.FileTypes, Content = _fileTypesView });
        _pane.AddTab(PaneTab.FileTypes);
    }

    /// <summary>A new tree is shown: the tab sums its files.</summary>
    private void UseFileTypes(TreeViewModel view)
    {
        if (_fileTypes is { } old)
        {
            old.FilterApplied -= FileTypes_FilterApplied;
            old.Dispose();
        }

        var fileTypes = new FileTypesViewModel(view, TimeProvider.System);
        fileTypes.FilterApplied += FileTypes_FilterApplied;
        _fileTypes = fileTypes;
        _fileTypesView.DataContext = fileTypes;
        SyncFileTypesActive();
    }

    private void SyncFileTypesActive()
    {
        if (_fileTypes is { } fileTypes)
        {
            fileTypes.IsActive = _pane.IsVisible && _pane.SelectedTab == PaneTab.FileTypes;
        }

        SyncTreemapActive();
    }

    /// <summary>Shows the pattern in the Filter box without starting the debounce that would apply it again.</summary>
    private void FileTypes_FilterApplied(object? sender, string pattern)
    {
        _filterTimer.Stop();
        _settingFilterFromTab = true;
        try
        {
            FilterBox.Text = pattern;
        }
        finally
        {
            _settingFilterFromTab = false;
        }
    }
}
