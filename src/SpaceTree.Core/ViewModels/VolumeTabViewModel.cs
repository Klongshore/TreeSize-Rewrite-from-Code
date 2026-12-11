using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>
/// Everything one Volume's tab shows: its Scan Root, its tree (<see cref="View"/>), the Filter text, the selected pane tab and
/// the pane view models computed from the tree. The pane's width and open state are app-wide settings and stay in
/// <see cref="ViewPaneViewModel"/>.
/// </summary>
public sealed class VolumeTabViewModel : ObservableObject
{
    private readonly ViewPaneViewModel? _pane;
    private readonly TimeProvider _time;
    private ScanRoot _scanRoot;
    private TreeViewModel _view;
    private LargestFilesViewModel _largestFiles;
    private FileTypesViewModel _fileTypes;
    private TreemapViewModel _treemap;
    private PaneTab _paneTab;
    private string _filterText = "";

    /// <param name="pane">The app-wide pane: supplies the remembered selected tab and Largest Files count. Null in tests.</param>
    public VolumeTabViewModel(ScanRoot root, TreeViewModel view, ViewPaneViewModel? pane = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(view);
        _scanRoot = root;
        _view = view;
        _pane = pane;
        _time = time ?? TimeProvider.System;
        _paneTab = pane?.SelectedTab ?? PaneTab.LargestFiles;
        (_largestFiles, _fileTypes, _treemap) = CreatePaneViewModels(view);
        view.PropertyChanged += View_PropertyChanged;
    }

    public ScanRoot ScanRoot => _scanRoot;

    /// <summary>Identifies the tab's Volume: the name of its Index file.</summary>
    public string IndexKey => _scanRoot.Volume.IndexKey;

    public TreeViewModel View => _view;

    public LargestFilesViewModel LargestFiles => _largestFiles;

    public FileTypesViewModel FileTypes => _fileTypes;

    public TreemapViewModel Treemap => _treemap;

    /// <summary>"System (C:)", or "(C:)" when the Volume has no label.</summary>
    public string Header
    {
        get
        {
            var volume = _scanRoot.Volume;
            var letter = "(" + volume.RootPath.TrimEnd('\\', '/') + ")";
            return volume.Label.Length == 0 ? letter : volume.Label + " " + letter;
        }
    }

    public bool IsScanning => _view.IsScanning;

    public bool IsStale => _view.IsStale;

    /// <summary>What the Filter box holds. The view applies it to <see cref="View"/> once typing pauses.</summary>
    public string FilterText
    {
        get => _filterText;
        set => SetProperty(ref _filterText, value ?? "");
    }

    /// <summary>The tab selected in this tab's pane; also remembered app-wide through the pane.</summary>
    public PaneTab PaneTab
    {
        get => _paneTab;
        set
        {
            if (SetProperty(ref _paneTab, value) && _pane is not null)
            {
                _pane.SelectedTab = value;
            }
        }
    }

    /// <summary>
    /// Shows another Scan Root and tree in this tab: the pane view models are recreated for the new tree, and the selected
    /// pane tab and Filter text are kept.
    /// </summary>
    public void SwitchTo(ScanRoot root, TreeViewModel view)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(view);
        if (ReferenceEquals(view, _view))
        {
            return;
        }

        _view.PropertyChanged -= View_PropertyChanged;
        _largestFiles.Dispose();
        _fileTypes.Dispose();
        _treemap.Dispose();

        var wasScanning = _view.IsScanning;
        var wasStale = _view.IsStale;
        _scanRoot = root;
        _view = view;
        (_largestFiles, _fileTypes, _treemap) = CreatePaneViewModels(view);
        view.PropertyChanged += View_PropertyChanged;

        OnPropertyChanged(nameof(ScanRoot));
        OnPropertyChanged(nameof(IndexKey));
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(View));
        OnPropertyChanged(nameof(LargestFiles));
        OnPropertyChanged(nameof(FileTypes));
        OnPropertyChanged(nameof(Treemap));
        if (wasScanning != view.IsScanning)
        {
            OnPropertyChanged(nameof(IsScanning));
        }

        if (wasStale != view.IsStale)
        {
            OnPropertyChanged(nameof(IsStale));
        }
    }

    private (LargestFilesViewModel, FileTypesViewModel, TreemapViewModel) CreatePaneViewModels(TreeViewModel view) =>
    (
        new LargestFilesViewModel(view, _time, _pane?.LargestFilesCount ?? new AppSettings().LargestFilesCount, count =>
        {
            if (_pane is not null)
            {
                _pane.LargestFilesCount = count;
            }
        }),
        new FileTypesViewModel(view, _time),
        new TreemapViewModel(view, _time)
    );

    private void View_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TreeViewModel.IsScanning) or nameof(TreeViewModel.IsStale))
        {
            OnPropertyChanged(e.PropertyName);
        }
    }
}
