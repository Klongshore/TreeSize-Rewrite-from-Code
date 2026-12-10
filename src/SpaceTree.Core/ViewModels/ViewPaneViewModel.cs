using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceTree.Core.ViewModels;

/// <summary>
/// The right-hand pane beside the tree: whether it is open, how wide, and which tab is selected. The pane shows only
/// while it is open and has a tab. Every change to those three settings is handed to <c>save</c>.
/// </summary>
public sealed class ViewPaneViewModel : ObservableObject
{
    private readonly Action<AppSettings> _save;
    private AppSettings _settings;
    private PaneTab _selectedTab;

    public ViewPaneViewModel(AppSettings initial, Action<AppSettings> save)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(save);
        _settings = initial with { PaneWidthFraction = SettingsStore.ClampPaneWidthFraction(initial.PaneWidthFraction) };
        _save = save;
        _selectedTab = initial.PaneTab;
        AvailableTabs = [];
    }

    public ObservableCollection<PaneTab> AvailableTabs { get; }

    public bool IsOpen
    {
        get => _settings.PaneOpen;
        set
        {
            if (value == _settings.PaneOpen)
            {
                return;
            }

            _settings = _settings with { PaneOpen = value };
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsVisible));
            _save(_settings);
        }
    }

    public double WidthFraction
    {
        get => _settings.PaneWidthFraction;
        set
        {
            var clamped = SettingsStore.ClampPaneWidthFraction(value);
            if (clamped == _settings.PaneWidthFraction)
            {
                return;
            }

            _settings = _settings with { PaneWidthFraction = clamped };
            OnPropertyChanged();
            _save(_settings);
        }
    }

    /// <summary>The selected tab. While the remembered tab isn't available yet this is the first available one.</summary>
    public PaneTab SelectedTab
    {
        get => AvailableTabs.Count > 0 && !AvailableTabs.Contains(_selectedTab) ? AvailableTabs[0] : _selectedTab;
        set
        {
            // Selecting what is already shown (a TabControl echoing the fallback back) must not replace the remembered tab.
            if (value == SelectedTab)
            {
                return;
            }

            _selectedTab = value;
            _settings = _settings with { PaneTab = value };
            OnPropertyChanged();
            _save(_settings);
        }
    }

    /// <summary>How many files Largest Files lists: 100, 500 or 1000.</summary>
    public int LargestFilesCount
    {
        get => _settings.LargestFilesCount;
        set
        {
            if (value == _settings.LargestFilesCount)
            {
                return;
            }

            _settings = _settings with { LargestFilesCount = value };
            OnPropertyChanged();
            _save(_settings);
        }
    }

    public bool IsVisible => IsOpen && AvailableTabs.Count > 0;

    /// <summary>Adds a tab unless it is there already. The remembered tab stays as saved even when another is shown for now.</summary>
    public void AddTab(PaneTab tab)
    {
        if (AvailableTabs.Contains(tab))
        {
            return;
        }

        AvailableTabs.Add(tab);
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(SelectedTab));
    }
}
