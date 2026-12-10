using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core;

/// <summary>
/// Remembers results between runs: at launch it reopens the last-used Volume's Index as a Stale view and updates it with a
/// background Scan; after every completed Scan it saves the tree as that Volume's Index.
/// </summary>
public sealed class LaunchCoordinator
{
    /// <summary>Indexes not opened or saved for longer than this are deleted at launch.</summary>
    public static readonly TimeSpan IndexLifetime = TimeSpan.FromDays(90);

    private readonly IndexStore _indexes;
    private readonly IVolumeProvider _volumes;
    private readonly Func<ScanRoot, IScanner> _scannerFor;
    private readonly TimeProvider _time;

    /// <summary>Background and live Scans can finish together: one Index file is written at a time.</summary>
    private readonly Lock _saveLock = new();

    /// <param name="scannerFor">The scanner to update a Stale view of a Scan Root with.</param>
    public LaunchCoordinator(IndexStore indexes, IVolumeProvider volumes, Func<ScanRoot, IScanner> scannerFor, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(volumes);
        ArgumentNullException.ThrowIfNull(scannerFor);
        ArgumentNullException.ThrowIfNull(time);
        _indexes = indexes;
        _volumes = volumes;
        _scannerFor = scannerFor;
        _time = time;
    }

    /// <summary>
    /// Deletes old Indexes, then decides what to show: the given Scan Root, else the most recent Index if its Volume is
    /// present (as a Stale view), else the Volume picker. Reads the disk: call it off the UI thread.
    /// </summary>
    public LaunchPlan Plan(string? scanRootArgument)
    {
        _indexes.DeleteOlderThan(IndexLifetime);
        if (scanRootArgument is not null)
        {
            return new LaunchPlan.Scan(scanRootArgument);
        }

        if (_indexes.GetMostRecent() is not { } indexKey
            || _volumes.GetVolumes().FirstOrDefault(v => v.IndexKey == indexKey) is not { } volume
            || !_indexes.TryLoad(indexKey, out var tree, out var header))
        {
            return new LaunchPlan.ShowPicker();
        }

        var scanRootPath = OnVolume(header.ScanRootPath, volume);
        if (scanRootPath != header.ScanRootPath)
        {
            // Every FullPath in the Stale tree must point at where the Volume is now, not where it was.
            tree.Root.Name = scanRootPath;
        }

        var view = new TreeViewModel(tree);
        view.MarkStale(TimeZoneInfo.ConvertTime(new DateTimeOffset(header.ScannedAtUtc), _time.LocalTimeZone));
        return new LaunchPlan.ShowIndex(new ScanRoot(scanRootPath, volume), view);
    }

    /// <summary>
    /// Scans <paramref name="root"/> in the background into a separate tree, leaving the Stale <paramref name="staleView"/>
    /// as it is. When the Scan completes, the new tree is saved as the Index and replaces the Stale one; otherwise the
    /// view says the update failed. Await it on the UI thread: the view is changed where the call was made.
    /// </summary>
    public async Task UpdateAsync(TreeViewModel staleView, ScanRoot root, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(staleView);
        ArgumentNullException.ThrowIfNull(root);
        ItemTree? newTree;
        try
        {
            newTree = await Task.Run(() => ScanAndSaveAsync(root, ct), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // Whatever went wrong (the Volume vanished, a scanner bug), the Stale tree is still worth showing.
            newTree = null;
        }

        if (newTree is null)
        {
            staleView.MarkUpdateFailed();
        }
        else
        {
            staleView.ReplaceTree(newTree);
        }
    }

    /// <summary>Saves the tree of a live Scan as its Volume's Index, if the Scan completed and all of its records are applied.</summary>
    /// <returns>True when the Index was saved.</returns>
    public bool SaveIfCompleted(TreeViewModel view, ScanRoot root)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(root);
        return view is { Status: ScanStatus.Completed, Tree: { } tree, Outcome: { } outcome } && TrySave(tree, root, outcome, CancellationToken.None);
    }

    /// <returns>The completed Scan's tree, already saved; null when the Scan didn't complete.</returns>
    private async Task<ItemTree?> ScanAndSaveAsync(ScanRoot root, CancellationToken ct)
    {
        var sink = new BuilderSink();
        var outcome = await _scannerFor(root).ScanAsync(root, sink, progress: null, ct).ConfigureAwait(false);
        if (!outcome.Completed || ct.IsCancellationRequested)
        {
            return null;
        }

        var tree = sink.Build();
        TrySave(tree, root, outcome, ct);
        return tree;
    }

    /// <param name="ct">Once cancelled, the tree is no longer wanted (a newer Scan replaced it): nothing is saved.</param>
    internal bool TrySave(ItemTree tree, ScanRoot root, ScanOutcome outcome, CancellationToken ct)
    {
        try
        {
            lock (_saveLock)
            {
                if (ct.IsCancellationRequested)
                {
                    return false;
                }

                var header = new IndexHeader(root.Volume.IndexKey, root.Path, outcome.Kind, _time.GetUtcNow().UtcDateTime, outcome.Journal, 0);
                _indexes.Save(tree, header);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // No Index this time (disk full, no IndexKey, ...): the results on screen are unaffected.
            return false;
        }
    }

    /// <summary>
    /// The Index's Scan Root path on the Volume as it is mounted now: a USB stick saved as "E:\Photos" and back as F:\
    /// gives "F:\Photos". A path that still leads to the Volume (say through a folder mount), or that doesn't start with a
    /// drive letter, is kept as it is.
    /// </summary>
    private string OnVolume(string scanRootPath, VolumeInfo volume)
    {
        var hasDriveLetter = scanRootPath.Length >= 3 && char.IsAsciiLetter(scanRootPath[0])
            && scanRootPath[1] == ':' && scanRootPath[2] == '\\';
        if (!hasDriveLetter || scanRootPath.StartsWith(volume.RootPath, StringComparison.OrdinalIgnoreCase)
            || StillOnVolume(scanRootPath, volume.IndexKey))
        {
            return scanRootPath;
        }

        var rest = scanRootPath[3..];
        return volume.RootPath.EndsWith('\\') ? volume.RootPath + rest : volume.RootPath + '\\' + rest;
    }

    private bool StillOnVolume(string path, string indexKey)
    {
        try
        {
            return _volumes.GetVolumeFor(path)?.IndexKey == indexKey;
        }
        catch (Exception)
        {
            // The drive letter is gone, or its Volume can't be read: the path no longer leads anywhere.
            return false;
        }
    }

    /// <summary>Builds a tree from scanner threads. The builder isn't thread-safe, so each record is added under a lock.</summary>
    private sealed class BuilderSink : IItemSink
    {
        private readonly ItemTreeBuilder _builder = new();
        private readonly Lock _lock = new();

        public void Add(in ItemRecord record)
        {
            lock (_lock)
            {
                _builder.Add(record);
            }
        }

        public ItemTree Build()
        {
            lock (_lock)
            {
                return _builder.Build();
            }
        }
    }
}
