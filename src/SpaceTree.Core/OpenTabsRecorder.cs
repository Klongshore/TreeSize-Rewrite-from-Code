using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core;

/// <summary>
/// Remembers which Volume tabs are open and which is selected, in <see cref="AppSettings.OpenVolumes"/> and
/// <see cref="AppSettings.SelectedIndexKey"/>. Volumes saved last time but not restored (a USB stick that isn't plugged in)
/// stay in the list after the open tabs, until their Volume is opened in a tab. Use from the UI thread.
/// </summary>
public sealed class OpenTabsRecorder
{
    private readonly SettingsStore _store;
    private readonly List<OpenVolume> _notRestored;

    /// <param name="notRestored">The saved Volumes launch couldn't restore; see <see cref="SessionPlan.NotRestored"/>.</param>
    public OpenTabsRecorder(SettingsStore store, IEnumerable<OpenVolume> notRestored)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(notRestored);
        _store = store;
        _notRestored = [.. notRestored];
    }

    /// <summary>Saves the open tabs in tab order, then the remembered Volumes with no tab, and the selection.</summary>
    /// <exception cref="IOException">The settings couldn't be written.</exception>
    public void Save(VolumeTabsViewModel tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        var open = tabs.Tabs.Select(t => new OpenVolume(t.IndexKey, t.ScanRoot.Path)).ToList();
        _notRestored.RemoveAll(n => open.Any(o => o.IndexKey == n.IndexKey));
        _store.Save(_store.Load() with
        {
            OpenVolumes = [.. open, .. _notRestored],
            SelectedIndexKey = tabs.SelectedTab?.IndexKey,
        });
    }
}
