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
    private readonly ScanQueue? _queue;

    /// <summary>Background and live Scans can finish together: one Index file is written at a time.</summary>
    private readonly Lock _saveLock = new();

    /// <summary>Saves are numbered when the tree is copied; an older copy never overwrites a newer one. Guarded by the save lock.</summary>
    private readonly Dictionary<string, long> _writtenSequence = [];

    private long _sequence;

    /// <param name="scannerFor">The scanner to update a Stale view of a Scan Root with.</param>
    /// <param name="queue">Background Scans wait their turn in it; null runs them at once.</param>
    public LaunchCoordinator(IndexStore indexes, IVolumeProvider volumes, Func<ScanRoot, IScanner> scannerFor, TimeProvider time, ScanQueue? queue = null)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(volumes);
        ArgumentNullException.ThrowIfNull(scannerFor);
        ArgumentNullException.ThrowIfNull(time);
        _indexes = indexes;
        _volumes = volumes;
        _scannerFor = scannerFor;
        _time = time;
        _queue = queue;
    }

    /// <summary>
    /// Deletes old Indexes, then decides what to show: the given Scan Root, else the most recent Index if its Volume is
    /// present (as a Stale view), else the Volume picker. Reads the disk: call it off the UI thread.
    /// </summary>
    public LaunchPlan Plan(string? scanRootArgument)
    {
        _indexes.DeleteOlderThan(IndexLifetime);
        return PlanCore(scanRootArgument);
    }

    /// <summary>
    /// Deletes old Indexes, then decides what to show at launch: with a Scan Root argument just that (no restore); else every
    /// <see cref="AppSettings.OpenVolumes"/> entry whose Volume is present and whose Index loads, as a Stale view, in the saved
    /// order; else, when none could be restored, what <see cref="Plan"/> decides with no argument. Reads the disk: call it off
    /// the UI thread.
    /// </summary>
    public SessionPlan PlanSession(AppSettings settings, string? scanRootArgument)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _indexes.DeleteOlderThan(IndexLifetime);
        if (scanRootArgument is not null)
        {
            // Nothing is restored, but the saved Volumes stay remembered.
            return new SessionPlan([], null, settings.OpenVolumes, PlanCore(scanRootArgument));
        }

        var restored = new List<RestoredTab>();
        var notRestored = new List<OpenVolume>();
        IReadOnlyList<VolumeInfo>? present = null;
        foreach (var open in settings.OpenVolumes)
        {
            present ??= _volumes.GetVolumes();
            var tab = restored.Any(r => r.ScanRoot.Volume.IndexKey == open.IndexKey)
                ? null
                : Restore(open.IndexKey, present.FirstOrDefault(v => v.IndexKey == open.IndexKey));
            if (tab is not null)
            {
                restored.Add(tab);
            }
            else if (!notRestored.Any(n => n.IndexKey == open.IndexKey) && restored.All(r => r.ScanRoot.Volume.IndexKey != open.IndexKey))
            {
                notRestored.Add(open);
            }
        }

        if (restored.Count == 0)
        {
            return new SessionPlan([], null, notRestored, PlanCore(null));
        }

        var selected = restored.Any(r => r.ScanRoot.Volume.IndexKey == settings.SelectedIndexKey)
            ? settings.SelectedIndexKey
            : restored[0].ScanRoot.Volume.IndexKey;
        return new SessionPlan(restored, selected, notRestored, null);
    }

    private LaunchPlan PlanCore(string? scanRootArgument)
    {
        if (scanRootArgument is not null)
        {
            return new LaunchPlan.Scan(scanRootArgument);
        }

        return _indexes.GetMostRecent() is { } indexKey
            && _volumes.GetVolumes().FirstOrDefault(v => v.IndexKey == indexKey) is { } volume
            && Restore(indexKey, volume) is { } tab
            ? new LaunchPlan.ShowIndex(tab.ScanRoot, tab.View)
            : new LaunchPlan.ShowPicker();
    }

    /// <summary>The Index of a present Volume as a Stale view; null when the Volume is absent or its Index is missing or bad.</summary>
    private RestoredTab? Restore(string indexKey, VolumeInfo? volume)
    {
        if (volume is null || !_indexes.TryLoad(indexKey, out var tree, out var header))
        {
            return null;
        }

        var scanRootPath = OnVolume(header.ScanRootPath, volume);
        if (scanRootPath != header.ScanRootPath)
        {
            // Every FullPath in the Stale tree must point at where the Volume is now, not where it was.
            tree.Root.Name = scanRootPath;
        }

        var view = new TreeViewModel(tree);
        view.MarkStale(TimeZoneInfo.ConvertTime(new DateTimeOffset(header.ScannedAtUtc), _time.LocalTimeZone));
        return new RestoredTab(new ScanRoot(scanRootPath, volume), view, header);
    }

    /// <summary>
    /// Scans <paramref name="root"/> in the background into a separate tree, leaving the Stale <paramref name="staleView"/>
    /// as it is. When the Scan completes, the new tree is saved as the Index and replaces the Stale one; otherwise the
    /// view says the update failed. Await it on the UI thread: the view is changed where the call was made.
    /// </summary>
    /// <param name="owner">What the Scan waits in the <see cref="ScanQueue"/> as (the tab); the view when null.</param>
    public async Task UpdateAsync(TreeViewModel staleView, ScanRoot root, CancellationToken ct, object? owner = null)
    {
        ArgumentNullException.ThrowIfNull(staleView);
        ArgumentNullException.ThrowIfNull(root);
        ItemTree? newTree;
        try
        {
            newTree = await Task.Run(() => ScanAndSaveAsync(root, owner ?? staleView, ct), CancellationToken.None).ConfigureAwait(true);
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

    /// <summary>
    /// Saves the tree of a live Scan as its Volume's Index, if the Scan completed and all of its records are applied. The tree
    /// is copied on the calling (UI) thread and written on another, so the window doesn't freeze; the tree may change meanwhile.
    /// </summary>
    /// <returns>True when the Index was saved.</returns>
    public Task<bool> SaveIfCompletedAsync(TreeViewModel view, ScanRoot root)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(root);
        return view is { Status: ScanStatus.Completed, Tree: { } tree, Outcome: { } outcome }
            ? SaveAsync(tree, root, outcome, CancellationToken.None)
            : Task.FromResult(false);
    }

    /// <summary>
    /// Saves the tree after a Refresh. The Index keeps the Kind, journal position and date of the Scan that made it: only one
    /// folder was scanned again, and a later Catch-up replays the journal from that position. Nothing is saved unless the
    /// view's tree is a sound Index: finished (not a running or cancelled Scan), not Stale, and an Index for the Volume exists
    /// (or the view's own completed Scan says how it was made).
    /// </summary>
    /// <returns>True when the Index was saved.</returns>
    public Task<bool> SaveRefreshedAsync(TreeViewModel view, ScanRoot root)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(root);
        if (view is not { Tree: { } tree, IsScanning: false, IsStale: false } || view.Status == ScanStatus.Cancelled)
        {
            return Task.FromResult(false);
        }

        if (_indexes.TryReadHeader(root.Volume.IndexKey, out var existing))
        {
            return SaveAsync(tree, root, new ScanOutcome(existing.ScanKind, Completed: true, existing.Journal), CancellationToken.None, existing.ScannedAtUtc);
        }

        return view.Outcome is { } outcome ? SaveAsync(tree, root, outcome, CancellationToken.None) : Task.FromResult(false);
    }

    /// <summary>Copies the tree here and writes the copy on a thread-pool thread.</summary>
    /// <param name="scannedAtUtc">When the tree was scanned; now when null.</param>
    internal Task<bool> SaveAsync(ItemTree tree, ScanRoot root, ScanOutcome outcome, CancellationToken ct, DateTime? scannedAtUtc = null)
    {
        var header = new IndexHeader(root.Volume.IndexKey, root.Path, outcome.Kind, scannedAtUtc ?? _time.GetUtcNow().UtcDateTime, outcome.Journal, 0);
        var snapshot = IndexStore.Snapshot(tree);
        var sequence = Interlocked.Increment(ref _sequence);
        return Task.Run(() => Write(snapshot, header, sequence, ct), CancellationToken.None);
    }

    /// <returns>The completed Scan's tree, already saved; null when the Scan didn't complete.</returns>
    private async Task<ItemTree?> ScanAndSaveAsync(ScanRoot root, object owner, CancellationToken ct)
    {
        var sink = new BuilderSink();
        var scanner = _scannerFor(root);
        var outcome = await (_queue is null ? scanner : new QueuedScanner(_queue, owner, scanner)).ScanAsync(root, sink, progress: null, ct).ConfigureAwait(false);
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
        var header = new IndexHeader(root.Volume.IndexKey, root.Path, outcome.Kind, _time.GetUtcNow().UtcDateTime, outcome.Journal, 0);
        return Write(IndexStore.Snapshot(tree), header, Interlocked.Increment(ref _sequence), ct);
    }

    /// <summary>Writes a snapshot unless it was cancelled or a newer snapshot of the same Index has already been written.</summary>
    private bool Write(IndexSnapshot snapshot, IndexHeader header, long sequence, CancellationToken ct)
    {
        try
        {
            lock (_saveLock)
            {
                if (ct.IsCancellationRequested || _writtenSequence.GetValueOrDefault(header.IndexKey) > sequence)
                {
                    return false;
                }

                _indexes.Save(snapshot, header);
                _writtenSequence[header.IndexKey] = sequence;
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
