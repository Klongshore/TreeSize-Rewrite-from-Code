using SpaceTree.Core.Ntfs;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core;

/// <summary>What <see cref="CatchUpCoordinator.RunAsync"/> did.</summary>
public enum CatchUpOutcome
{
    /// <summary>The tree was brought up to date from the change journal (and the Index saved if anything changed).</summary>
    CaughtUp,

    /// <summary>The journal couldn't be used, so a full Fast Scan replaced the tree.</summary>
    FullScanned,

    /// <summary>
    /// The journal couldn't be used, and the view can't show another tree (a live Scan filled it): the caller starts a new
    /// live Scan of the same Scan Root instead.
    /// </summary>
    NeedsLiveScan,

    /// <summary>Nothing was done: no tree to update, a Scan is running, or the Catch-up was cancelled.</summary>
    Skipped,
}

/// <summary>
/// Catch-up: keeps an NTFS Index current by replaying the change journal since the position stored in the Index, instead of
/// rescanning. Silently falls back to a full Fast Scan whenever the journal can't be trusted: it is missing, has another ID,
/// no longer reaches back to the stored position, overflowed while being read, or more than <see cref="MaxChangedFiles"/>
/// files changed.
/// </summary>
public sealed class CatchUpCoordinator
{
    /// <summary>More distinct changed files than this and a full Fast Scan is quicker than reading each file's record.</summary>
    public const int MaxChangedFiles = 50_000;

    private readonly IndexStore _indexes;
    private readonly Func<VolumeInfo, IChangeJournal?> _openJournal;
    private readonly LaunchCoordinator _launch;
    private readonly bool _isAdministrator;

    /// <param name="openJournal">Opens the change journal of a Volume; null when it can't be (the Volume can't be read raw).</param>
    /// <param name="launch">Saves the Index, and runs the full Scan of the fallback.</param>
    /// <param name="isAdministrator">Whether the app runs as administrator; Catch-up needs that.</param>
    public CatchUpCoordinator(IndexStore indexes, Func<VolumeInfo, IChangeJournal?> openJournal, LaunchCoordinator launch, bool isAdministrator)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(openJournal);
        ArgumentNullException.ThrowIfNull(launch);
        _indexes = indexes;
        _openJournal = openJournal;
        _launch = launch;
        _isAdministrator = isAdministrator;
    }

    /// <summary>True on a local NTFS Volume when running as administrator: the Volumes whose Index a Catch-up keeps current.</summary>
    public bool IsAvailableFor(VolumeInfo volume)
    {
        ArgumentNullException.ThrowIfNull(volume);
        return _isAdministrator && ScanCoordinator.SupportsFastScan(volume);
    }

    /// <summary>
    /// What to do after the Stale view of an Index is shown: a Catch-up where one is possible (see <see cref="IsAvailableFor"/>),
    /// otherwise the background Scan of <see cref="LaunchCoordinator.UpdateAsync"/>. Await it on the UI thread.
    /// </summary>
    public async Task UpdateStaleAsync(TreeViewModel staleView, ScanRoot root, CancellationToken ct, object? owner = null)
    {
        ArgumentNullException.ThrowIfNull(staleView);
        ArgumentNullException.ThrowIfNull(root);
        if (!IsAvailableFor(root.Volume))
        {
            await _launch.UpdateAsync(staleView, root, ct, owner).ConfigureAwait(true);
            return;
        }

        if (await RunAsync(staleView, root, ct, owner).ConfigureAwait(true) == CatchUpOutcome.Skipped)
        {
            staleView.MarkUpdateFailed();
        }
    }

    /// <summary>
    /// Brings <paramref name="view"/>'s tree up to date: reads the changes off the UI thread, applies them to the tree and
    /// saves the Index (with the new journal position) when the tree changed. Only the full Fast Scan of the fallback waits in the
    /// <see cref="ScanQueue"/> (the one of <see cref="LaunchCoordinator"/>), as <paramref name="owner"/> (the tab; the view when null). Await it on the UI thread: the view is changed
    /// where the call was made, and the tree is copied there for the Index, which is written on another thread.
    /// </summary>
    public async Task<CatchUpOutcome> RunAsync(TreeViewModel view, ScanRoot root, CancellationToken ct, object? owner = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(root);
        if (view.Tree is not { } tree || view.IsScanning || ct.IsCancellationRequested)
        {
            return CatchUpOutcome.Skipped;
        }

        Changes? changes;
        try
        {
            changes = await Task.Run(() => ReadChanges(root), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // Whatever went wrong while reading (the Volume can't be opened raw, a record is unreadable): scan instead.
            changes = null;
        }

        if (ct.IsCancellationRequested || !ReferenceEquals(view.Tree, tree) || view.IsScanning)
        {
            return CatchUpOutcome.Skipped;
        }

        if (changes is null)
        {
            return await FullScanAsync(view, root, ct, owner).ConfigureAwait(true);
        }

        var result = view.ApplyCatchUp(changes.States, changes.CreatedFileIds);
        if (result.NeedsFullScan)
        {
            return await FullScanAsync(view, root, ct, owner).ConfigureAwait(true);
        }

        if (result.TreeChanged)
        {
            await _launch.SaveAsync(tree, root, new ScanOutcome(ScanKind.Fast, Completed: true, changes.Position), ct).ConfigureAwait(true);
        }

        return CatchUpOutcome.CaughtUp;
    }

    private async Task<CatchUpOutcome> FullScanAsync(TreeViewModel view, ScanRoot root, CancellationToken ct, object? owner)
    {
        if (!view.CanReplaceTree)
        {
            return CatchUpOutcome.NeedsLiveScan;
        }

        await _launch.UpdateAsync(view, root, ct, owner).ConfigureAwait(true);
        return CatchUpOutcome.FullScanned;
    }

    /// <summary>Steps 1 to 3: the stored position, checked against the journal, then the changed files and their states.</summary>
    /// <returns>Null when a full Scan is needed.</returns>
    private Changes? ReadChanges(ScanRoot root)
    {
        if (!_indexes.TryReadHeader(root.Volume.IndexKey, out var header) || header.Journal is not { } stored)
        {
            return null;
        }

        using var journal = _openJournal(root.Volume);
        if (journal is null || journal.Query() is not { } info)
        {
            return null;
        }

        // The journal must still be the one the position came from, still reach back to it, and not be behind it.
        if (info.JournalId != stored.JournalId || stored.NextUsn < info.FirstUsn || stored.NextUsn > info.NextUsn)
        {
            return null;
        }

        // The position to store is the one noted before reading: changes made meanwhile are replayed next time.
        if (journal.ReadChanges(stored, info.NextUsn) is not { } changed || changed.FileIds.Count > MaxChangedFiles)
        {
            return null;
        }

        // The folders the files were in come along: their own date changed when a file in them was created, deleted or renamed.
        var fileIds = changed.FileIds.Concat(changed.ParentFileIds ?? []).Distinct().Where(id => !FileStateFactory.IsMetadataFile(id)).ToList();
        var states = fileIds.Count == 0 ? [] : journal.ReadStates(fileIds);
        return new Changes(states, changed.CreatedFileIds, new JournalPosition(info.JournalId, info.NextUsn));
    }

    private sealed record Changes(IReadOnlyList<FileState> States, IReadOnlySet<ulong> CreatedFileIds, JournalPosition Position);
}
