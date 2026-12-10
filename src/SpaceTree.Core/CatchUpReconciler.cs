namespace SpaceTree.Core;

/// <summary>What <see cref="CatchUpReconciler.Apply"/> found.</summary>
/// <param name="NeedsFullScan">
/// The changes can't be applied to the tree reliably, so the tree must be rebuilt by a full Scan: the Scan Root itself was
/// deleted, or a folder arrived in the tree that wasn't created since the last Scan (it moved in from outside the Scan Root),
/// so what is inside it isn't known.
/// </param>
/// <param name="TreeChanged">Anything in the tree was added, removed or changed.</param>
public sealed record CatchUpResult(bool NeedsFullScan, bool TreeChanged);

/// <summary>
/// Catch-up in Core: brings an <see cref="ItemTree"/> up to date with the current <see cref="FileState"/> of every file the
/// change journal reported, without a Scan. Totals, lower bounds and hard-link carriers stay right through the same
/// bookkeeping a Refresh and a Recycle use.
/// </summary>
public static class CatchUpReconciler
{
    /// <summary>
    /// Makes the Items of each file match its state: Items of a file that no longer exists are removed (a folder takes
    /// its subtree with it); otherwise the set of (parent, name) Items is made to match <see cref="FileState.Names"/> (a name
    /// whose parent isn't in the tree, say outside the Scan Root, has no Item), and sizes, flags and dates are updated.
    /// A renamed or moved folder carries its subtree. Deletes are applied first, then folders (parents before the folders
    /// below them), then files.
    /// </summary>
    /// <param name="createdFileIds">
    /// The files the journal says were created since the last Scan. A new folder that isn't one of them moved in from
    /// outside the Scan Root with contents the tree doesn't know: <see cref="CatchUpResult.NeedsFullScan"/>. Null means every
    /// new folder was created.
    /// </param>
    public static CatchUpResult Apply(ItemTree tree, IReadOnlyList<FileState> states, IReadOnlySet<ulong>? createdFileIds = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(states);
        var run = new Run(tree, createdFileIds);

        foreach (var state in states.Where(s => !s.Exists))
        {
            run.Delete(state);
        }

        run.ApplyFolders(states.Where(s => s.Exists && s.Flags.HasFlag(ItemFlags.Folder)).ToList());
        foreach (var state in states.Where(s => s.Exists && !s.Flags.HasFlag(ItemFlags.Folder)))
        {
            run.Apply(state, force: true);
        }

        ItemTree.SortChanged(run.Changed);
        return new CatchUpResult(run.NeedsFullScan, run.Changed.Count > 0);
    }

    private sealed class Run(ItemTree tree, IReadOnlySet<ulong>? createdFileIds)
    {
        public HashSet<Item> Changed { get; } = [];

        public bool NeedsFullScan { get; private set; }

        /// <summary>Folder states not applied yet: a folder must wait for any of these that it hangs below.</summary>
        private readonly HashSet<ulong> _unappliedFolders = [];

        public void Delete(FileState state)
        {
            foreach (var item in tree.FindByFileId(state.FileId))
            {
                if (item.Parent is null)
                {
                    NeedsFullScan = true;  // the Scan Root is gone
                }
                else if (tree.Contains(item))
                {
                    tree.Remove(item, Changed);
                }
            }
        }

        public void ApplyFolders(List<FileState> folders)
        {
            foreach (var folder in folders)
            {
                _unappliedFolders.Add(folder.FileId);
            }

            // A folder moved below another moved or created folder waits until that one is in place.
            while (folders.Count > 0)
            {
                var waiting = new List<FileState>();
                foreach (var folder in folders)
                {
                    if (!Apply(folder, force: false))
                    {
                        waiting.Add(folder);
                    }
                }

                if (waiting.Count == folders.Count)
                {
                    // Nothing can go first (a corrupt journal, or a parent that is never found): do what can be done.
                    foreach (var folder in waiting)
                    {
                        Apply(folder, force: true);
                    }

                    return;
                }

                folders = waiting;
            }
        }

        /// <returns>False when the state has to wait for a folder it hangs below (only when not <paramref name="force"/>).</returns>
        public bool Apply(FileState state, bool force)
        {
            var items = tree.FindByFileId(state.FileId);
            if (items.Count > 0 && items[0].Parent is null)
            {
                ApplyToScanRoot(items[0], state);
                _unappliedFolders.Remove(state.FileId);
                return true;
            }

            var kind = state.Flags & (ItemFlags.Folder | ItemFlags.Link);
            var existed = items.Count > 0;
            if (items.Exists(i => (i.Flags & (ItemFlags.Folder | ItemFlags.Link)) != kind))
            {
                // A file that became a folder or a Link (or back) is a different Item altogether.
                foreach (var item in items)
                {
                    tree.Remove(item, Changed);
                }

                items.Clear();
                existed = false;
            }

            var wanted = new List<(Item Parent, string Name)>();
            foreach (var (parentFileId, name) in state.Names)
            {
                var parent = tree.FindByFileId(parentFileId).Find(p => p.Children is not null);
                if (parent is null && !force && _unappliedFolders.Contains(parentFileId) && parentFileId != state.FileId)
                {
                    return false;
                }

                if (parent is not null && !wanted.Contains((parent, name)))
                {
                    wanted.Add((parent, name));
                }
            }

            if (!force && items.Exists(i => wanted.Exists(w => IsBelow(w.Parent, i))))
            {
                return false;  // moving a folder below its own contents: those have to move out first
            }

            _unappliedFolders.Remove(state.FileId);
            var own = new ItemRecord(0, 0, "", state.SizeOnDisk, state.LogicalSize, state.LastModifiedUtc, state.Flags, state.FileId);
            var unmatchedItems = items.Where(i => !wanted.Contains((i.Parent!, i.Name))).ToList();
            var unmatchedNames = wanted.Where(w => !items.Exists(i => ReferenceEquals(i.Parent, w.Parent) && i.Name == w.Name)).ToList();

            // Items whose (parent, name) is still wanted keep their place and take the new values.
            foreach (var item in items.Except(unmatchedItems))
            {
                Update(item, own);
            }

            // A rename or move: an Item whose place is no longer wanted goes to a wanted place that has no Item yet.
            var paired = Math.Min(unmatchedItems.Count, unmatchedNames.Count);
            for (var i = 0; i < paired; i++)
            {
                if (IsBelow(unmatchedNames[i].Parent, unmatchedItems[i]))
                {
                    // Only reached when forced: the target is inside what is being moved.
                    tree.Remove(unmatchedItems[i], Changed);
                    continue;
                }

                tree.Relocate(unmatchedItems[i], unmatchedNames[i].Parent, unmatchedNames[i].Name, own, Changed);
            }

            foreach (var item in unmatchedItems.Skip(paired).Where(i => tree.Contains(i)))
            {
                tree.Remove(item, Changed);
            }

            foreach (var (parent, name) in unmatchedNames.Skip(paired))
            {
                if (tree.Contains(parent))
                {
                    tree.Add(parent, own with { Name = name }, Changed);
                    if (!existed && state.Flags.HasFlag(ItemFlags.Folder) && createdFileIds is not null && !createdFileIds.Contains(state.FileId))
                    {
                        NeedsFullScan = true;  // moved in from outside the Scan Root: its contents are unknown
                    }
                }
            }

            return true;
        }

        private void ApplyToScanRoot(Item root, FileState state)
        {
            // Its own name and place are the Scan Root's path, which Catch-up doesn't follow; only its date and flags change.
            var flags = state.Flags | ItemFlags.Folder;
            if (root.Flags != flags || root.OwnLastModifiedUtc != state.LastModifiedUtc)
            {
                tree.UpdateFolder(root, new ItemRecord(root.Id, 0, root.Name, 0, 0, state.LastModifiedUtc, flags, root.FileId), Changed);
            }
        }

        private void Update(Item item, ItemRecord own)
        {
            if (item.IsFolder)
            {
                if (item.Flags != own.Flags || item.OwnLastModifiedUtc != own.LastModifiedUtc)
                {
                    tree.UpdateFolder(item, own with { Id = item.Id }, Changed);
                }

                return;
            }

            if (item.Flags != own.Flags || item.OwnSizeOnDisk != own.SizeOnDisk || item.OwnLogicalSize != own.LogicalSize
                || item.OwnLastModifiedUtc != own.LastModifiedUtc)
            {
                tree.Relocate(item, item.Parent!, item.Name, own, Changed);
            }
        }

        /// <summary>True when <paramref name="folder"/> is <paramref name="item"/> or hangs below it.</summary>
        private static bool IsBelow(Item folder, Item item)
        {
            for (Item? next = folder; next is not null; next = next.Parent)
            {
                if (ReferenceEquals(next, item))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
