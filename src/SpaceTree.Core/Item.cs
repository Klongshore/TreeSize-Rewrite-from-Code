namespace SpaceTree.Core;

/// <summary>A file or folder in an <see cref="ItemTree"/>.</summary>
public sealed class Item
{
    private readonly List<Item>? _children;

    internal Item(in ItemRecord record)
    {
        // A Link is never followed: it has size 0 and no children, whatever the record says.
        var isLink = record.Flags.HasFlag(ItemFlags.Link);
        Id = record.Id;
        Name = record.Name;
        OwnSizeOnDisk = isLink ? 0 : record.SizeOnDisk;
        OwnLogicalSize = isLink ? 0 : record.LogicalSize;
        SizeOnDisk = OwnSizeOnDisk;
        LogicalSize = OwnLogicalSize;
        OwnLastModifiedUtc = record.LastModifiedUtc;
        LastModifiedUtc = record.LastModifiedUtc;
        Flags = record.Flags;
        FileId = record.FileId;
        _children = record.Flags.HasFlag(ItemFlags.Folder) && !isLink ? [] : null;
        IsLowerBound = record.Flags.HasFlag(ItemFlags.Unreadable);
    }

    public ulong Id { get; }

    /// <summary>Null for the Scan Root.</summary>
    public Item? Parent { get; private set; }

    /// <summary>Sorted by <see cref="ItemOrder.Default"/>; null for files.</summary>
    public IReadOnlyList<Item>? Children => _children;

    /// <summary>The Item's own name; for the Scan Root, its full path.</summary>
    public string Name { get; internal set; }

    /// <summary>The Scan Root's path joined with every Name below it, built by walking up the parents.</summary>
    public string FullPath
    {
        get
        {
            if (Parent is null)
            {
                return Name;
            }

            var names = new List<string>();
            var item = this;
            for (; item.Parent is not null; item = item.Parent)
            {
                names.Add(item.Name);
            }

            names.Reverse();
            var below = string.Join('\\', names);
            return item.Name.EndsWith('\\') ? item.Name + below : item.Name + '\\' + below;
        }
    }

    /// <summary>The Item's own allocation as reported by the scanner (0 for folders).</summary>
    public long OwnSizeOnDisk { get; }

    /// <summary>The Item's own length as reported by the scanner (0 for folders).</summary>
    public long OwnLogicalSize { get; }

    /// <summary>
    /// Total Size on Disk: the Item's own for files, the sum over all children for folders
    /// (a hard link counted elsewhere adds 0).
    /// </summary>
    public long SizeOnDisk { get; private set; }

    /// <summary>Total Logical Size: the Item's own for files, the sum over all children for folders.</summary>
    public long LogicalSize { get; private set; }

    /// <summary>The Item's own last write time as reported by the scanner.</summary>
    public DateTime OwnLastModifiedUtc { get; private set; }

    /// <summary>The newest last write time of the Item itself and anything inside it.</summary>
    public DateTime LastModifiedUtc { get; private set; }

    /// <summary>Number of files below this Item (every hard link counts); 0 for files.</summary>
    public long Files { get; private set; }

    /// <summary>Number of folders below this Item, not counting the Item itself; 0 for files.</summary>
    public long Folders { get; private set; }

    /// <summary>
    /// <see cref="SizeOnDisk"/> as a percentage of the parent's; 0 when the parent's is 0, 100 for the Scan Root.
    /// A hard link counted elsewhere adds nothing to its parent, so its share is 0: siblings always add up to 100.
    /// </summary>
    public double PercentOfParent =>
        Parent is null ? 100.0
        : Parent.SizeOnDisk == 0 ? 0.0
        : CountedSizeOnDisk * 100.0 / Parent.SizeOnDisk;

    public ItemFlags Flags { get; private set; }

    /// <summary>NTFS file reference; 0 when unknown.</summary>
    public ulong FileId { get; }

    /// <summary>
    /// True when the totals are only "at least" values: the Item is Unreadable or has a lower-bound Item below it.
    /// </summary>
    public bool IsLowerBound { get; private set; }

    /// <summary>
    /// For a hard link that doesn't count toward folder totals: the member of its hard-link group that does
    /// (the one with the smallest full path). Null for every other Item.
    /// </summary>
    public Item? HardLinkCarrier { get; internal set; }

    internal bool IsFolder => _children is not null;

    /// <summary>
    /// A file whose FileId is known, so it may share its data with other hard links. All ones is
    /// FILE_INVALID_FILE_ID (ReFS reports it when the id doesn't fit in 64 bits), so it is as unknown as 0.
    /// </summary>
    internal bool CanBeHardLinked =>
        _children is null && FileId is not 0 and not ulong.MaxValue && !Flags.HasFlag(ItemFlags.Link);

    /// <summary>What this Item adds to its parent's totals: nothing for a hard link counted elsewhere.</summary>
    internal long CountedSizeOnDisk => HardLinkCarrier is null ? SizeOnDisk : 0;

    internal long CountedLogicalSize => HardLinkCarrier is null ? LogicalSize : 0;

    /// <summary>
    /// What this Item and everything below it add to the counts of each folder above it. An Item flagged Folder
    /// counts as a folder, including a folder Link (which has no children).
    /// </summary>
    internal (long Files, long Folders) CountedItems =>
        Flags.HasFlag(ItemFlags.Folder) ? (Files, Folders + 1) : (Files + 1, Folders);

    /// <summary>Adds the deltas to the counts of every folder above this Item.</summary>
    internal void AddToAncestorCounts(long files, long folders)
    {
        for (var folder = Parent; folder is not null; folder = folder.Parent)
        {
            folder.Files += files;
            folder.Folders += folders;
        }
    }

    /// <summary>Raises the newest date of every folder above this Item to this Item's, where it is newer.</summary>
    internal void RaiseAncestorLastModified()
    {
        for (var folder = Parent; folder is not null && folder.LastModifiedUtc < LastModifiedUtc; folder = folder.Parent)
        {
            folder.LastModifiedUtc = LastModifiedUtc;
        }
    }

    /// <summary>
    /// Recomputes <see cref="LastModifiedUtc"/> for this folder from its own date and its children's, then for each
    /// folder above it, stopping as soon as one doesn't change. Call it after a child was removed.
    /// </summary>
    internal void RefreshLastModified()
    {
        for (var folder = this; folder is not null; folder = folder.Parent)
        {
            var newest = folder.NewestOfSelfAndChildren();
            if (newest == folder.LastModifiedUtc)
            {
                return;
            }

            folder.LastModifiedUtc = newest;
        }
    }

    private DateTime NewestOfSelfAndChildren()
    {
        var newest = OwnLastModifiedUtc;
        foreach (var child in _children ?? [])
        {
            if (child.LastModifiedUtc > newest)
            {
                newest = child.LastModifiedUtc;
            }
        }

        return newest;
    }

    /// <summary>Adds the deltas to the totals of every folder above this Item.</summary>
    internal void AddToAncestorTotals(long sizeOnDisk, long logicalSize)
    {
        for (var folder = Parent; folder is not null; folder = folder.Parent)
        {
            folder.SizeOnDisk += sizeOnDisk;
            folder.LogicalSize += logicalSize;
        }
    }

    /// <summary>
    /// Recomputes <see cref="IsLowerBound"/> for this folder from its children, then for each folder above it,
    /// stopping as soon as one doesn't change. Call it after a child was added or removed.
    /// </summary>
    internal void RefreshLowerBound()
    {
        for (var folder = this; folder is not null; folder = folder.Parent)
        {
            var isLowerBound = folder.ComputeLowerBound();
            if (isLowerBound == folder.IsLowerBound)
            {
                return;
            }

            folder.IsLowerBound = isLowerBound;
        }
    }

    private bool ComputeLowerBound()
    {
        if (Flags.HasFlag(ItemFlags.Unreadable))
        {
            return true;
        }

        if (_children is not null)
        {
            foreach (var child in _children)
            {
                if (child.IsLowerBound)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Takes the flags and own last-modified time a new Scan reported for this folder (say, it became readable). Its
    /// lower bound and <see cref="LastModifiedUtc"/> are left to <see cref="RefreshLowerBound"/> and <see cref="RefreshLastModified"/>.
    /// </summary>
    internal void UpdateOwn(in ItemRecord record)
    {
        Flags = record.Flags;
        OwnLastModifiedUtc = record.LastModifiedUtc;
    }

    internal void AddChild(Item child)
    {
        child.Parent = this;
        _children!.Add(child);
    }

    /// <summary>Detaches the child; totals and lower bounds are left to the caller.</summary>
    internal void RemoveChild(Item child)
    {
        _children!.Remove(child);
        child.Parent = null;
    }

    /// <summary>Re-sorts this folder's children after they were added to or their totals changed.</summary>
    internal void SortChildren() => _children?.Sort(ItemOrder.Default);

    /// <summary>Sets this folder's totals from its children's and sorts them. Children must be finished first.</summary>
    internal void Finish()
    {
        if (_children is null)
        {
            return;
        }

        long sizeOnDisk = 0;
        long logicalSize = 0;
        long files = 0;
        long folders = 0;
        var lastModifiedUtc = OwnLastModifiedUtc;
        var isLowerBound = Flags.HasFlag(ItemFlags.Unreadable);
        foreach (var child in _children)
        {
            sizeOnDisk += child.CountedSizeOnDisk;
            logicalSize += child.CountedLogicalSize;
            var (childFiles, childFolders) = child.CountedItems;
            files += childFiles;
            folders += childFolders;
            if (child.LastModifiedUtc > lastModifiedUtc)
            {
                lastModifiedUtc = child.LastModifiedUtc;
            }

            isLowerBound |= child.IsLowerBound;
        }

        SizeOnDisk = sizeOnDisk;
        LogicalSize = logicalSize;
        Files = files;
        Folders = folders;
        LastModifiedUtc = lastModifiedUtc;
        IsLowerBound = isLowerBound;
        _children.Sort(ItemOrder.Default);
    }
}
