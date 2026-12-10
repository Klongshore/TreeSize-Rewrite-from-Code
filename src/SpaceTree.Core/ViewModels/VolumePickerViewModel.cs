using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SpaceTree.Core.ViewModels;

/// <summary>Lists the ready Volumes and turns the user's choice of Volume or folder into a <see cref="ScanRoot"/>.</summary>
public sealed class VolumePickerViewModel : ObservableObject
{
    private readonly IVolumeProvider _volumes;

    public VolumePickerViewModel(IVolumeProvider volumes)
    {
        ArgumentNullException.ThrowIfNull(volumes);
        _volumes = volumes;
        ReloadCommand = new RelayCommand(Reload);
        ScanVolumeCommand = new RelayCommand<VolumeInfo>(v => ScanVolume(v!), v => v is not null);
        ScanFolderCommand = new RelayCommand<string>(p => ScanFolder(p!), p => !string.IsNullOrWhiteSpace(p));
        Reload();
    }

    /// <summary>Raised when the user has chosen what to Scan.</summary>
    public event EventHandler<ScanRoot>? ScanRootChosen;

    public ObservableCollection<VolumeViewModel> Volumes { get; } = [];

    public IRelayCommand ReloadCommand { get; }

    public IRelayCommand<VolumeInfo> ScanVolumeCommand { get; }

    public IRelayCommand<string> ScanFolderCommand { get; }

    /// <summary>Lists the Volumes again, e.g. after a drive was plugged in or removed.</summary>
    public void Reload()
    {
        Volumes.Clear();
        foreach (var volume in _volumes.GetVolumes())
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
