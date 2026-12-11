using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;
using SpaceTree.Scanners;

namespace SpaceTree.App;

public partial class MainWindow : Window, ITabHost
{
    private readonly IVolumeProvider _volumes = new WindowsVolumeProvider();
    private VolumePickerViewModel? _picker;

    /// <summary>Null until launch has opened the Index folder, and for good if it couldn't: Scans then aren't saved.</summary>
    private LaunchCoordinator? _launch;

    private readonly VolumeTabsViewModel _tabs;

    /// <summary>The view and the strip's item of each open tab.</summary>
    private readonly Dictionary<VolumeTabViewModel, (VolumeTabView View, TabItem Item)> _open = [];

    /// <summary>True while the strip is being brought in line with <see cref="_tabs"/>, so its own selection events are ignored.</summary>
    private bool _syncingTabs;

    /// <summary>Shows or hides the right-hand pane (View > Side pane, Ctrl+Shift+P).</summary>
    public static readonly RoutedUICommand ToggleSidePaneCommand = new("Side pane", nameof(ToggleSidePaneCommand), typeof(MainWindow));

    /// <summary>Moves the focus to the Filter box (Ctrl+F).</summary>
    public static readonly RoutedUICommand FocusFilterCommand = new("Filter", nameof(FocusFilterCommand), typeof(MainWindow));

    /// <summary>Exports the whole Scan Root (Ctrl+E).</summary>
    public static readonly RoutedUICommand ExportCommand = new("Export…", nameof(ExportCommand), typeof(MainWindow));

    private readonly SettingsStore _settingsStore = new(SettingsFolder);
    private readonly ViewPaneViewModel _pane;
    private readonly ScanQueue _scanQueue = new();

    public MainWindow()
    {
        _pane = new ViewPaneViewModel(_settingsStore.Load(), SavePaneSettings);
        _tabs = new VolumeTabsViewModel(_pane, _scanQueue);
        _tabs.TabClosing += (_, tab) => _open[tab].View.Shutdown();
        _tabs.TabsChanged += (_, _) => SyncTabStrip();
        InitializeComponent();
        InitializeLiveUpdates();
        SidePaneMenuItem.DataContext = _pane;
        _pane.AvailableTabs.CollectionChanged += (_, _) => UpdateSidePaneMenuItem();
        VolumeTabView.RegisterPaneTabs(_pane);
        UpdateSidePaneMenuItem();
        Title = AppInfo.Name;

        Loaded += MainWindow_Loaded;
        Activated += MainWindow_Activated;
    }

    Window ITabHost.Window => this;

    HwndSource? ITabHost.HwndSource => PresentationSource.FromVisual(this) as HwndSource;

    UserPrompts ITabHost.Prompts => _prompts ??= new UserPrompts(this, SuspendLiveUpdatesScope);

    private UserPrompts? _prompts;

    ScanCoordinator ITabHost.Coordinator => _coordinator;

    ScanQueue ITabHost.ScanQueue => _scanQueue;

    LaunchCoordinator? ITabHost.Launch => _launch;

    CatchUpCoordinator? ITabHost.CatchUp => _catchUp;

    CatchUpGate ITabHost.CatchUpGate => _catchUpGate;

    LiveUpdates ITabHost.LiveUpdates => _liveUpdates;

    ViewPaneViewModel ITabHost.Pane => _pane;

    IDisposable ITabHost.SuspendLiveUpdates() => SuspendLiveUpdatesScope();

    Func<Task>? ITabHost.RefreshVolumeFor(ScanRoot root) => RefreshVolumeFor(root);

    void ITabHost.RootShown() => UpdateLiveUpdatesAvailability();

    void ITabHost.ShowPicker() => ShowPicker();

    void ITabHost.RestartAsAdministrator(ScanRoot root) => RestartAsAdministrator(root);

    /// <summary>%LOCALAPPDATA%\{AppInfo.Name}: where settings.json lives.</summary>
    private static string SettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name);

    /// <summary>%LOCALAPPDATA%\{AppInfo.Name}\Indexes: one Index file per Volume.</summary>
    private static string IndexFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name, "Indexes");

    /// <summary>The pane saves its own copy of the settings: keep the Live updates choice and the open tabs, which it doesn't know about.</summary>
    private void SavePaneSettings(AppSettings settings)
    {
        var current = _settingsStore.Load();
        SaveSettings(settings with { LiveUpdates = _liveUpdates.IsEnabled, OpenVolumes = current.OpenVolumes, SelectedIndexKey = current.SelectedIndexKey });
    }

    /// <summary>Remembering the settings is a courtesy: a folder that can't be written to must not break the app.</summary>
    private void SaveSettings(AppSettings settings)
    {
        try
        {
            _settingsStore.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Settings not saved: {ex.Message}");
        }
    }

    private void UpdateSidePaneMenuItem()
    {
        var hasTabs = _pane.AvailableTabs.Count > 0;
        SidePaneMenuItem.IsEnabled = hasTabs;
        SidePaneMenuItem.ToolTip = hasTabs ? null : "No views yet";
        CommandManager.InvalidateRequerySuggested();
    }

    private void ToggleSidePane_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _pane.AvailableTabs.Count > 0;

    private void ToggleSidePane_Executed(object sender, ExecutedRoutedEventArgs e) => _pane.IsOpen = !_pane.IsOpen;

    private void FocusFilter_Executed(object sender, ExecutedRoutedEventArgs e) => SelectedView?.FocusFilter();

    private void Export_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = SelectedView is { CanExport: true };

    private void Export_Executed(object sender, ExecutedRoutedEventArgs e) => SelectedView?.StartExport(ExportKind.Tree);

    /// <summary>
    /// Scans the command-line Scan Root, else reopens the tabs of the last session (Stale) and updates them one after another,
    /// else reopens the last-used Volume's Index Stale, else shows the picker.
    /// </summary>
    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var scanRootPath = ScanRootArgument.Parse(Environment.GetCommandLineArgs()[1..]);
        SessionPlan session;
        try
        {
            // Loading an Index and listing the Volumes read the disk: keep the window responsive meanwhile.
            session = await Task.Run(() =>
            {
                var indexes = new IndexStore(IndexFolder, TimeProvider.System);
                _launch = new LaunchCoordinator(indexes, _volumes, root => _coordinator.ChooseScanner(root.Volume), TimeProvider.System, _scanQueue);
                _catchUp = new CatchUpCoordinator(indexes, NtfsChangeJournal.TryOpen, _launch, _coordinator.IsAdministrator);
                return _launch.PlanSession(_settingsStore.Load(), scanRootPath);
            });
            UpdateLiveUpdatesAvailability();
        }
        catch (Exception)
        {
            // No Index folder or no readable Index: launch as if there had never been one.
            LaunchPlan fallback = scanRootPath is null ? new LaunchPlan.ShowPicker() : new LaunchPlan.Scan(scanRootPath);
            session = new SessionPlan([], null, _settingsStore.Load().OpenVolumes, fallback);
        }

        // Opening the restored tabs raises TabsChanged for each: remember the tabs only once all are open (a half-open list
        // would forget the rest), but before the updates start, which can take minutes.
        _openTabs = new OpenTabsRecorder(_settingsStore, session.NotRestored);
        var restored = session.Tabs.Count > 0 && _launch is not null ? OpenRestoredTabs(session) : [];
        _tabs.TabsChanged += (_, _) => SaveOpenTabs();

        if (restored.Count > 0 && _launch is not null)
        {
            SaveOpenTabs();
            await UpdateRestoredTabsAsync(session, restored, _launch);
            return;
        }

        switch (session.FallbackPlan)
        {
            case LaunchPlan.Scan scan:
                StartScan(scan.ScanRootPath);
                break;
            case LaunchPlan.ShowIndex index when _launch is not null:
                _ = OpenTab(index.ScanRoot, index.View).ShowStale(_launch, index.ScanRoot, index.View);
                break;
            default:
                ShowPicker();
                break;
        }

        SaveOpenTabs();
    }

    private OpenTabsRecorder? _openTabs;

    private void SaveOpenTabs()
    {
        try
        {
            _openTabs?.Save(_tabs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Open tabs not saved: {ex.Message}");
        }
    }

    /// <summary>Opens every restored tab showing its Stale Index and selects the remembered one.</summary>
    private List<(RestoredTab Restored, VolumeTabViewModel Tab)> OpenRestoredTabs(SessionPlan session)
    {
        var tabs = session.Tabs.Select(restored => (Restored: restored, Tab: _tabs.Open(restored.ScanRoot, restored.View))).ToList();
        _tabs.SelectedTab = tabs.First(t => t.Restored.ScanRoot.Volume.IndexKey == session.SelectedIndexKey).Tab;
        return tabs;
    }

    /// <summary>Updates the restored tabs one at a time: the selected tab first, then left to right (each waits in the Scan queue if it needs a Scan).</summary>
    private async Task UpdateRestoredTabsAsync(SessionPlan session, List<(RestoredTab Restored, VolumeTabViewModel Tab)> tabs, LaunchCoordinator launch)
    {
        foreach (var restored in session.UpdateOrder)
        {
            var tab = tabs.First(t => t.Restored == restored).Tab;
            if (_open.TryGetValue(tab, out var open))
            {
                await open.View.ShowStale(launch, restored.ScanRoot, restored.View);
            }
        }
    }

    /// <summary>The view of the selected tab; null while the "+" tab (the picker) is selected.</summary>
    private VolumeTabView? SelectedView =>
        _tabs.SelectedTab is { } tab && _open.TryGetValue(tab, out var open) ? open.View : null;

    /// <summary>Shows <paramref name="root"/> in its Volume's tab (adding one if needed), selects the tab and returns its view.</summary>
    private VolumeTabView OpenTab(ScanRoot root, TreeViewModel view) => _open[_tabs.Open(root, _ => view)].View;

    /// <summary>Brings the strip's items and selection in line with <see cref="_tabs"/>, and Live Updates with the selected tab.</summary>
    private void SyncTabStrip()
    {
        var wasPicking = ReferenceEquals(TabStrip.SelectedItem, AddTabItem);
        _syncingTabs = true;
        try
        {
            foreach (var closed in _open.Keys.Where(t => !_tabs.Tabs.Contains(t)).ToList())
            {
                TabStrip.Items.Remove(_open[closed].Item);
                _open.Remove(closed);
            }

            for (var i = 0; i < _tabs.Tabs.Count; i++)
            {
                var tab = _tabs.Tabs[i];
                if (!_open.TryGetValue(tab, out var open))
                {
                    var item = new TabItem { Header = tab, HeaderTemplate = (DataTemplate)TabStrip.FindResource("VolumeTabHeader"), Tag = tab };
                    open = (new VolumeTabView(this, tab), item);
                    item.Content = open.View;
                    _open[tab] = open;
                    TabStrip.Items.Insert(i, item);
                }
            }

            TabStrip.SelectedItem = _tabs.SelectedTab is { } selected ? _open[selected].Item : AddTabItem;
        }
        finally
        {
            _syncingTabs = false;
        }

        UpdateLiveUpdatesAvailability();

        // Landing on the "+" tab (say, after the last tab closed) lists the drives afresh; staying on it doesn't.
        if (_tabs.SelectedTab is null && !wasPicking)
        {
            ReloadPicker();
        }
    }

    private void TabStrip_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingTabs || !ReferenceEquals(e.OriginalSource, TabStrip))
        {
            return;
        }

        // The "+" tab shows the picker and leaves no Volume tab selected: Live Updates and Catch-up then have no target.
        // Selecting nothing runs SyncTabStrip, which skips the picker reload because the strip is already on "+": do it here.
        _tabs.SelectedTab = TabStrip.SelectedItem is TabItem { Tag: VolumeTabViewModel tab } ? tab : null;
        if (_tabs.SelectedTab is null)
        {
            ReloadPicker();
        }
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: VolumeTabViewModel tab })
        {
            _tabs.Close(tab);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        foreach (var (view, _) in _open.Values)
        {
            view.Shutdown();
        }

        base.OnClosing(e);
    }

    /// <summary>Selects the "+" tab, which shows the picker, and lists the drives afresh.</summary>
    private void ShowPicker()
    {
        if (ReferenceEquals(TabStrip.SelectedItem, AddTabItem))
        {
            ReloadPicker();
        }
        else
        {
            TabStrip.SelectedItem = AddTabItem; // SelectionChanged reloads the picker
        }
    }

    private void ReloadPicker()
    {
        if (_picker is null)
        {
            _picker = new VolumePickerViewModel(_volumes);
            _picker.ScanRootChosen += (_, root) => StartScan(root);
            Picker.DataContext = _picker;
        }

        _picker.ReloadCommand.Execute(null);
    }

    /// <summary>Scans a path given on the command line; falls back to the picker if its Volume can't be read.</summary>
    private void StartScan(string path)
    {
        try
        {
            StartScan(new ScanRoot(path, _volumes.GetVolumeFor(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowPicker();
            MessageBox.Show(this, $"Can't scan {path}: {ex.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>File > Scan all local Volumes: a tab per fixed Volume, each with a queued Scan.</summary>
    private void ScanAllLocal_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _tabs.ScanAllLocal(_volumes.GetVolumes(), _ => new TreeViewModel(), (tab, root) => _open[tab].View.StartScan(root, tab.View));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Can't list the Volumes: {ex.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Scans <paramref name="root"/> in its Volume's tab, adding and selecting the tab if the Volume has none.</summary>
    private void StartScan(ScanRoot root)
    {
        var view = new TreeViewModel();
        OpenTab(root, view).StartScan(root, view);
    }
}
