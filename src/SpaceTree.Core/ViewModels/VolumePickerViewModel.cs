using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SpaceTree.Core.ViewModels;

/// <summary>Lists the ready Volumes and turns the user's choice of Volume or folder into a <see cref="ScanRoot"/>.</summary>
public sealed class VolumePickerViewModel : ObservableObject
{
    private readonly IVolumeProvider _volumes;
    private VolumeViewModel? _selectedVolume;

    public VolumePickerViewModel(IVolumeProvider volumes)
    {
        ArgumentNullException.ThrowIfNull(volumes);
        _volumes = volumes;
        ReloadCommand = new AsyncRelayCommand(ReloadAsync);
        ScanVolumeCommand = new RelayCommand<VolumeInfo>(v => ScanVolume(v!), v => v is not null);
        ScanFolderCommand = new RelayCommand<string>(p => ScanFolder(p!), p => !string.IsNullOrWhiteSpace(p));
    }

    /// <summary>Raised when the user has chosen what to Scan.</summary>
    public event EventHandler<ScanRoot>? ScanRootChosen;

    /// <summary>Empty until <see cref="ReloadAsync"/> has run.</summary>
    public ObservableCollection<VolumeViewModel> Volumes { get; } = [];

    /// <summary>The Volume highlighted in the list; <see cref="ScanVolumeCommand"/> re-checks whether it can run when this changes.</summary>
    public VolumeViewModel? SelectedVolume
    {
        get => _selectedVolume;
        set
        {
            if (SetProperty(ref _selectedVolume, value))
            {
                ScanVolumeCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand ReloadCommand { get; }

    public IRelayCommand<VolumeInfo> ScanVolumeCommand { get; }

    public IRelayCommand<string> ScanFolderCommand { get; }

    /// <summary>
    /// Lists the Volumes again, e.g. after a drive was plugged in or removed. The drives are queried on a background
    /// thread, because an offline network drive can take many seconds to answer.
    /// </summary>
    public async Task ReloadAsync()
    {
        var volumes = await Task.Run(_volumes.GetVolumes);
        Volumes.Clear();
        foreach (var volume in volumes)
        {
            Volumes.Add(new VolumeViewModel(volume));
        }
    }

    /// <summary>Chooses the whole Volume: the Scan Root is its root, e.g. "D:\".</summary>
    public ScanRoot ScanVolume(VolumeInfo volume)
    {
        ArgumentNullException.ThrowIfNull(volume);
        return Choose(new ScanRoot(volume.RootPath, volume));
    }

    /// <summary>Chooses a folder: the Scan Root is that folder, on the Volume that holds it.</summary>
    public ScanRoot ScanFolder(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Choose(new ScanRoot(path, _volumes.GetVolumeFor(path)));
    }

    private ScanRoot Choose(ScanRoot root)
    {
        ScanRootChosen?.Invoke(this, root);
        return root;
    }
}
