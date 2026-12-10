namespace SpaceTree.Core;

/// <summary>Sort orders for sibling Items.</summary>
public static class ItemOrder
{
    /// <summary>Size on Disk descending, then Name ascending (ordinal, case-insensitive).</summary>
    public static IComparer<Item> Default { get; } = For(SortColumn.SizeOnDisk, SortDirection.Descending);

    /// <summary>
    /// Sorts by <paramref name="column"/> in <paramref name="direction"/>; equal values always fall back to
    /// Name ascending (ordinal, case-insensitive), whatever the direction.
    /// </summary>
    public static IComparer<Item> For(SortColumn column, SortDirection direction)
    {
        Func<Item, Item, int> byColumn = column switch
        {
            SortColumn.Name => (x, y) => StringComparer.OrdinalIgnoreCase.Compare(x.Name, y.Name),
            SortColumn.SizeOnDisk => (x, y) => x.SizeOnDisk.CompareTo(y.SizeOnDisk),
            SortColumn.LogicalSize => (x, y) => x.LogicalSize.CompareTo(y.LogicalSize),
            // Siblings share a parent, so their shares compare like the sizes they add to it, with no division.
            SortColumn.PercentOfParent => (x, y) => x.CountedSizeOnDisk.CompareTo(y.CountedSizeOnDisk),
            SortColumn.Files => (x, y) => x.Files.CompareTo(y.Files),
            SortColumn.Folders => (x, y) => x.Folders.CompareTo(y.Folders),
            SortColumn.LastModified => (x, y) => x.LastModifiedUtc.CompareTo(y.LastModifiedUtc),
            _ => throw new ArgumentOutOfRangeException(nameof(column), column, null),
        };
        var sign = direction == SortDirection.Descending ? -1 : 1;
        return Comparer<Item>.Create((x, y) => Compare(x, y, byColumn, sign));
    }

    private static int Compare(Item? x, Item? y, Func<Item, Item, int> byColumn, int sign)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return 1;
        }

        if (y is null)
        {
            return -1;
        }

        var byValue = sign * byColumn(x, y);
        if (byValue != 0)
        {
            return byValue;
        }

        var byName = StringComparer.OrdinalIgnoreCase.Compare(x.Name, y.Name);

        // Names differing only in case are still ordered, so any input order gives the same tree.
        return byName != 0 ? byName : StringComparer.Ordinal.Compare(x.Name, y.Name);
    }
}
