namespace SpaceTree.Core;

/// <summary>Every Item below a Scan Root, with folder totals, sorted by <see cref="ItemOrder.Default"/>. Single-threaded.</summary>
public sealed class ItemTree
{
    private readonly HardLinkGroups _hardLinks;

    /// <summary>The Id the next Item added by <see cref="ReplaceSubtree"/> gets; 0 until first needed.</summary>
    private ulong _nextId;

    /// <summary>The Items by FileId; built by the first Catch-up that needs it, kept right from then on.</summary>
    private FileIdIndex? _byFileId;

    internal ItemTree(Item root, HardLinkGroups hardLinks)
    {
        Root = root;
        _hardLinks = hardLinks;
    }

    /// <summary>The Scan Root.</summary>
    public Item Root { get; }

    /// <summary>
    /// Bookkeeping for an Item just attached below a folder of this tree, for adding Items one at a time:
    /// groups it with its hard links, adds its share to every total and count above it, and updates the newest
    /// dates and lower bounds above it.
    /// The Item must be a file or a folder with no children yet. Re-sorting is left to the caller.
    /// </summary>
    /// <returns>The hard link that stopped being its group's carrier because of the Item, or null.</returns>
    internal Item? OnAttached(Item item)
    {
        var parent = item.Parent ?? throw new ArgumentException("The Item is not attached to a folder.", nameof(item));
        if (item.Children is { Count: > 0 })
        {
            throw new ArgumentException("Attach a folder before its children, one Item at a time.", nameof(item));
        }

        var displacedCarrier = _hardLinks.Add(item, moveTotals: true);
        item.AddToAncestorTotals(item.CountedSizeOnDisk, item.CountedLogicalSize);
        var (files, folders) = item.CountedItems;
        item.AddToAncestorCounts(files, folders);
        item.RaiseAncestorLastModified();
        if (item.IsLowerBound)
        {
            parent.RefreshLowerBound();
        }

        _byFileId?.Add(item);
        return displacedCarrier;
    }

    /// <summary>
    /// Removes an Item and everything below it, keeping the totals, lower bounds and hard-link carriers of the
    /// rest of the tree right, and re-sorting every folder whose children's sizes changed.
    /// </summary>
    /// <exception cref="ArgumentException">The Item is the Scan Root or not part of this tree.</exception>
    public void Remove(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Parent is null || !Contains(item.Parent))
        {
            throw new ArgumentException("Only an Item below this tree's Scan Root can be removed.", nameof(item));
        }

        var changed = new HashSet<Item>();
        AddWithAncestors(changed, item.Parent);
        foreach (var newCarrier in Detach(item))
        {
            AddWithAncestors(changed, newCarrier.Parent);
        }

        foreach (var folder in changed)
        {
            folder.SortChildren();
        }
    }

    /// <summary>
    /// Refresh: replaces everything below <paramref name="folder"/> with a new Scan of just that folder, keeping the
    /// totals, lower bounds and hard-link carriers of the whole tree right, and sorting every folder whose children or
    /// their sizes changed. The folder keeps its Item (and its row); its flags come from the new Scan.
    /// </summary>
    /// <param name="folder">A folder in this tree, the Scan Root included.</param>
    /// <param name="records">
    /// A Scan of the folder, in any order. Its Scan Root record (ParentId 0) stands for <paramref name="folder"/>; its Name
    /// is ignored. Records whose parent never arrived are left out, as when building a tree. The new Items get fresh Ids
    /// that are unique in this tree.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The folder isn't a folder of this tree, or the records don't hold exactly one Scan Root, a folder, or repeat an Id.
    /// The tree is unchanged.
    /// </exception>
    public void ReplaceSubtree(Item folder, IReadOnlyList<ItemRecord> records)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(records);
        if (!folder.IsFolder || !Contains(folder))
        {
            throw new ArgumentException("Only a folder of this tree can be refreshed.", nameof(folder));
        }

        var (scanRoot, childrenOf) = Group(records);

        var changed = new HashSet<Item>();
        foreach (var child in folder.Children!.ToList())
        {
            foreach (var newCarrier in Detach(child))
            {
                AddWithAncestors(changed, newCarrier.Parent);
            }
        }

        folder.UpdateOwn(scanRoot);
        folder.RefreshLowerBound();
        folder.RefreshLastModified();
        AddWithAncestors(changed, folder);

        // Parents first, one Item at a time, as OnAttached needs.
        var newFolders = new List<Item> { folder };
        var pending = new Stack<(Item Folder, ulong RecordId)>();
        pending.Push((folder, scanRoot.Id));
        while (pending.TryPop(out var next))
        {
            if (!childrenOf.TryGetValue(next.RecordId, out var children))
            {
                continue;
            }

            foreach (var record in children)
            {
                var item = new Item(record with { Id = NewId() });
                next.Folder.AddChild(item);
                if (OnAttached(item) is { } displacedCarrier)
                {
                    AddWithAncestors(changed, displacedCarrier.Parent);
                }

                if (item.IsFolder)
                {
                    newFolders.Add(item);
                    pending.Push((item, record.Id));
                }
            }
        }

        foreach (var changedFolder in changed.Concat(newFolders))
        {
            changedFolder.SortChildren();
        }
    }

    /// <summary>The Items in the tree with this FileId (one per hard link); empty when there is none.</summary>
    internal List<Item> FindByFileId(ulong fileId)
    {
        if (_byFileId is null)
        {
            var index = new FileIdIndex();
            foreach (var item in ItemsIn(Root))
            {
                index.Add(item);
            }

            _byFileId = index;
        }

        return _byFileId.Find(fileId);
    }

    /// <summary>
    /// Catch-up: attaches a new Item (a file, or a folder with no children yet) below <paramref name="parent"/> with a fresh Id.
    /// Every folder whose children or totals changed is added to <paramref name="changed"/>, to be sorted by <see cref="SortChanged"/>.
    /// </summary>
    internal Item Add(Item parent, in ItemRecord record, HashSet<Item> changed)
    {
        var item = new Item(record with { Id = NewId(), ParentId = parent.Id });
        parent.AddChild(item);
        Attached(item, changed);
        return item;
    }

    /// <summary>Catch-up: <see cref="Remove"/>, adding the folders to sort to <paramref name="changed"/> instead of sorting them.</summary>
    internal void Remove(Item item, HashSet<Item> changed)
    {
        AddWithAncestors(changed, item.Parent);
        foreach (var newCarrier in Detach(item))
        {
            AddWithAncestors(changed, newCarrier.Parent);
        }
    }

    /// <summary>
    /// Catch-up: puts a copy of <paramref name="item"/> and everything below it under <paramref name="newParent"/> as
    /// <paramref name="newName"/>, taking the old one out. A copy, because totals and hard-link carriers inside the
    /// subtree depend on where it hangs. The copy of the top Item keeps the Id; the Items below get fresh Ids.
    /// </summary>
    /// <param name="own">What the top Item reports about itself now (its Id, Name and ParentId are ignored); null keeps its own.</param>
    /// <returns>The copy of <paramref name="item"/>.</returns>
    internal Item Relocate(Item item, Item newParent, string newName, ItemRecord? own, HashSet<Item> changed)
    {
        Remove(item, changed);
        var topRecord = own ?? ToRecord(item);
        var top = new Item(topRecord with { Id = item.Id, Name = newName });
        newParent.AddChild(top);
        Attached(top, changed);

        var pending = new Stack<(Item Old, Item New)>();
        pending.Push((item, top));
        while (pending.TryPop(out var next))
        {
            foreach (var child in next.Old.Children ?? [])
            {
                var copy = new Item(ToRecord(child) with { Id = NewId() });
                next.New.AddChild(copy);
                Attached(copy, changed);
                pending.Push((child, copy));
            }
        }

        return top;
    }

    /// <summary>Catch-up: takes the new own date and flags of a folder (or the Scan Root) and keeps the dates above it right.</summary>
    internal void UpdateFolder(Item folder, in ItemRecord own, HashSet<Item> changed)
    {
        folder.UpdateOwn(own);
        folder.RefreshLowerBound();
        folder.RefreshLastModified();
        AddWithAncestors(changed, folder);
    }

    /// <summary>Sorts the folders collected by the Catch-up methods.</summary>
    internal static void SortChanged(HashSet<Item> changed)
    {
        foreach (var folder in changed)
        {
            folder.SortChildren();
        }
    }

    /// <summary>The Id for an Item added after the tree was built: unique in this tree.</summary>
    internal ulong NewId()
    {
        if (_nextId == 0)
        {
            _nextId = MaxId(Root) + 1;
        }

        return _nextId++;
    }

    private void Attached(Item item, HashSet<Item> changed)
    {
        AddWithAncestors(changed, item.Parent);
        if (OnAttached(item) is { } displacedCarrier)
        {
            AddWithAncestors(changed, displacedCarrier.Parent);
        }

        if (item.IsFolder)
        {
            changed.Add(item);
        }
    }

    private static ItemRecord ToRecord(Item item) => new(
        item.Id, item.Parent?.Id ?? 0, item.Name, item.OwnSizeOnDisk, item.OwnLogicalSize, item.OwnLastModifiedUtc, item.Flags, item.FileId);

    private static List<Item> ItemsIn(Item top)
    {
        var items = new List<Item>();
        var stack = new Stack<Item>();
        stack.Push(top);
        while (stack.TryPop(out var next))
        {
            items.Add(next);
            foreach (var child in next.Children ?? [])
            {
                stack.Push(child);
            }
        }

        return items;
    }

    /// <summary>True when <paramref name="item"/> is this tree's Scan Root or hangs below it.</summary>
    internal bool Contains(Item item)
    {
        while (item.Parent is not null)
        {
            item = item.Parent;
        }

        return ReferenceEquals(item, Root);
    }

    /// <summary>Detaches an Item below the Scan Root with all the bookkeeping of <see cref="Remove"/>.</summary>
    /// <returns>Hard links outside the Item that became their group's carrier.</returns>
    private List<Item> Detach(Item item)
    {
        var parent = item.Parent!;
        item.AddToAncestorTotals(-item.CountedSizeOnDisk, -item.CountedLogicalSize);
        var (files, folders) = item.CountedItems;
        item.AddToAncestorCounts(-files, -folders);
        parent.RemoveChild(item);
        parent.RefreshLowerBound();
        parent.RefreshLastModified();
        if (_byFileId is not null)
        {
            foreach (var removed in ItemsIn(item))
            {
                _byFileId.Remove(removed);
            }
        }

        return _hardLinks.Remove(FilesIn(item));
    }

    /// <summary>Checks a Scan's records and groups them by parent, before anything in the tree is changed.</summary>
    private static (ItemRecord ScanRoot, Dictionary<ulong, List<ItemRecord>> ChildrenOf) Group(IReadOnlyList<ItemRecord> records)
    {
        ItemRecord? scanRoot = null;
        var ids = new HashSet<ulong>();
        var childrenOf = new Dictionary<ulong, List<ItemRecord>>();
        foreach (var record in records)
        {
            if (!ids.Add(record.Id))
            {
                throw new ArgumentException($"Item Id {record.Id} was given twice.", nameof(records));
            }

            if (record.ParentId != 0)
            {
                if (!childrenOf.TryGetValue(record.ParentId, out var children))
                {
                    children = [];
                    childrenOf.Add(record.ParentId, children);
                }

                children.Add(record);
            }
            else if (scanRoot is not null)
            {
                throw new ArgumentException($"Items {scanRoot.Value.Id} and {record.Id} both claim to be the Scan Root.", nameof(records));
            }
            else
            {
                scanRoot = record;
            }
        }

        if (scanRoot is not { } found)
        {
            throw new ArgumentException("No Scan Root (an Item with ParentId 0) was given.", nameof(records));
        }

        if (!found.Flags.HasFlag(ItemFlags.Folder) || found.Flags.HasFlag(ItemFlags.Link))
        {
            throw new ArgumentException("The Scan Root of a Refresh must be a folder.", nameof(records));
        }

        return (found, childrenOf);
    }

    private static void AddWithAncestors(HashSet<Item> folders, Item? folder)
    {
        for (; folder is not null && folders.Add(folder); folder = folder.Parent)
        {
        }
    }

    private static ulong MaxId(Item root)
    {
        ulong max = 0;
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.TryPop(out var item))
        {
            max = Math.Max(max, item.Id);
            foreach (var child in item.Children ?? [])
            {
                stack.Push(child);
            }
        }

        return max;
    }

    private static List<Item> FilesIn(Item item)
    {
        var files = new List<Item>();
        var stack = new Stack<Item>();
        stack.Push(item);
        while (stack.TryPop(out var next))
        {
            if (next.Children is null)
            {
                files.Add(next);
                continue;
            }

            foreach (var child in next.Children)
            {
                stack.Push(child);
            }
        }

        return files;
    }
}
