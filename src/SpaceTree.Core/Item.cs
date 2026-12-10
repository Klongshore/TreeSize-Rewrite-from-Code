namespace SpaceTree.Core;

/// <summary>A file or folder in an <see cref="ItemTree"/>.</summary>
public sealed class Item
{
    private readonly List<Item>? _children;

    internal Item(in ItemRecord record)
    {
        Id = record.Id;
        Name = record.Name;
        OwnSizeOnDisk = record.SizeOnDisk;
        OwnLogicalSize = record.LogicalSize;
        SizeOnDisk = record.SizeOnDisk;
        LogicalSize = record.LogicalSize;
        LastModifiedUtc = record.LastModifiedUtc;
        Flags = record.Flags;
        FileId = record.FileId;
        _children = record.Flags.HasFlag(ItemFlags.Folder) ? [] : null;
    }

    public ulong Id { get; }

    /// <summary>Null for the Scan Root.</summary>
    public Item? Parent { get; private set; }

    /// <summary>Sorted by <see cref="ItemOrder.Default"/>; null for files.</summary>
    public IReadOnlyList<Item>? Children => _children;

    /// <summary>The Item's own name; for the Scan Root, its full path.</summary>
    public string Name { get; }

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

    /// <summary>Total Size on Disk: the Item's own for files, the sum over all children for folders.</summary>
    public long SizeOnDisk { get; private set; }

    /// <summary>Total Logical Size: the Item's own for files, the sum over all children for folders.</summary>
    public long LogicalSize { get; private set; }

    public DateTime LastModifiedUtc { get; }

    public ItemFlags Flags { get; }

    /// <summary>NTFS file reference; 0 when unknown.</summary>
    public ulong FileId { get; }

    internal bool IsFolder => _children is not null;

    internal void AddChild(Item child)
    {
        child.Parent = this;
        _children!.Add(child);
    }

    /// <summary>Adds a newly attached descendant's totals to this folder's.</summary>
    internal void AddToTotals(long sizeOnDisk, long logicalSize)
    {
        SizeOnDisk += sizeOnDisk;
        LogicalSize += logicalSize;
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
        foreach (var child in _children)
        {
            sizeOnDisk += child.SizeOnDisk;
            logicalSize += child.LogicalSize;
        }

        SizeOnDisk = sizeOnDisk;
        LogicalSize = logicalSize;
        _children.Sort(ItemOrder.Default);
    }
}
