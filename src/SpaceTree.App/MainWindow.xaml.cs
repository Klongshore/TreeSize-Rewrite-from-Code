using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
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

    /// <summary>The one Volume tab, created when the first Scan Root is shown.</summary>
    private VolumeTabView? _tab;

    /// <summary>Shows or hides the right-hand pane (View > Side pane, Ctrl+Shift+P).</summary>
    public static readonly RoutedUICommand ToggleSidePaneCommand = new("Side pane", nameof(ToggleSidePaneCommand), typeof(MainWindow));

    /// <summary>Moves the focus to the Filter box (Ctrl+F).</summary>
    public static readonly RoutedUICommand FocusFilterCommand = new("Filter", nameof(FocusFilterCommand), typeof(MainWindow));

    /// <summary>Exports the whole Scan Root (Ctrl+E).</summary>
    public static readonly RoutedUICommand ExportCommand = new("Export…", nameof(ExportCommand), typeof(MainWindow));

    private readonly SettingsStore _settingsStore = new(SettingsFolder);
    private readonly ViewPaneViewModel _pane;

    public MainWindow()
    {
        _pane = new ViewPaneViewModel(_settingsStore.Load(), SavePaneSettings);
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

    LaunchCoordinator? ITabHost.Launch => _launch;

    CatchUpCoordinator? ITabHost.CatchUp => _catchUp;

    CatchUpGate ITabHost.CatchUpGate => _catchUpGate;

    LiveUpdates ITabHost.LiveUpdates => _liveUpdates;

    ViewPaneViewModel ITabHost.Pane => _pane;

    IDisposable ITabHost.SuspendLiveUpdates() => SuspendLiveUpdatesScope();

    Func<Task>? ITabHost.RefreshVolumeFor(ScanRoot root) => RefreshVolumeFor(root);

    void ITabHost.RootShown(ScanRoot root)
    {
        _shownRoot = root;
        UpdateLiveUpdatesAvailability();
    }

    void ITabHost.ShowPicker() => ShowPicker();

    void ITabHost.RestartAsAdministrator(ScanRoot root) => RestartAsAdministrator(root);

    /// <summary>%LOCALAPPDATA%\{AppInfo.Name}: where settings.json lives.</summary>
    private static string SettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name);

    /// <summary>%LOCALAPPDATA%\{AppInfo.Name}\Indexes: one Index file per Volume.</summary>
    private static string IndexFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name, "Indexes");

    /// <summary>The pane saves its own copy of the settings: keep the Live updates choice, which it doesn't know about.</summary>
    private void SavePaneSettings(AppSettings settings) =>
        SaveSettings(settings with { LiveUpdates = _liveUpdates.IsEnabled });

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

    private void FocusFilter_Executed(object sender, ExecutedRoutedEventArgs e) => _tab?.FocusFilter();

    private void Export_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _tab is { CanExport: true };

    private void Export_Executed(object sender, ExecutedRoutedEventArgs e) => _tab?.StartExport(ExportKind.Tree);

    /// <summary>Scans the command-line Scan Root, else reopens the last-used Volume's Index Stale, else shows the picker.</summary>
    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var scanRootPath = ScanRootArgument.Parse(Environment.GetCommandLineArgs()[1..]);
        LaunchPlan plan;
        try
        {
            // Loading an Index and listing the Volumes read the disk: keep the window responsive meanwhile.
            plan = await Task.Run(() =>
            {
                var indexes = new IndexStore(IndexFolder, TimeProvider.System);
                _launch = new LaunchCoordinator(indexes, _volumes, root => _coordinator.ChooseScanner(root.Volume), TimeProvider.System);
                _catchUp = new CatchUpCoordinator(indexes, NtfsChangeJournal.TryOpen, _launch, _coordinator.IsAdministrator);
                return _launch.Plan(scanRootPath);
            });
            UpdateLiveUpdatesAvailability();
        }
        catch (Exception)
        {
            // No Index folder or no readable Index: launch as if there had never been one.
            plan = scanRootPath is null ? new LaunchPlan.ShowPicker() : new LaunchPlan.Scan(scanRootPath);
        }

        switch (plan)
        {
            case LaunchPlan.Scan scan:
                StartScan(scan.ScanRootPath);
                break;
            case LaunchPlan.ShowIndex index when _launch is not null:
                ShowTab(index.ScanRoot, index.View).ShowStale(_launch, index.ScanRoot, index.View);
                break;
            default:
                ShowPicker();
                break;
        }
    }

    /// <summary>Returns the Volume tab, creating it on the first Scan Root, and shows it in place of the picker.</summary>
    private VolumeTabView ShowTab(ScanRoot root, TreeViewModel view)
    {
        if (_tab is null)
        {
            _tab = new VolumeTabView(this, new VolumeTabViewModel(root, view, _pane));
            TabHost.Content = _tab;
        }

        Picker.Visibility = Visibility.Collapsed;
        TabHost.Visibility = Visibility.Visible;
        return _tab;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _tab?.Shutdown();
        base.OnClosing(e);
    }

    /// <summary>Shows the Volume picker, listing the drives afresh.</summary>
    private void ShowPicker()
    {
        if (_picker is null)
        {
            _picker = new VolumePickerViewModel(_volumes);
            _picker.ScanRootChosen += (_, root) => StartScan(root);
            Picker.DataContext = _picker;
        }

        TabHost.Visibility = Visibility.Collapsed;
        Picker.Visibility = Visibility.Visible;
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

    /// <summary>Replaces the tab's tree with a live-filling Scan of <paramref name="root"/>.</summary>
    private void StartScan(ScanRoot root)
    {
        var view = new TreeViewModel();
        ShowTab(root, view).StartScan(root, view);
    }
}
