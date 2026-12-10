namespace SpaceTree.Core;

/// <summary>Sort orders for sibling Items.</summary>
public static class ItemOrder
{
    /// <summary>Size on Disk descending, then Name ascending (ordinal, case-insensitive).</summary>
    public static IComparer<Item> Default { get; } = Comparer<Item>.Create(CompareDefault);

    private static int CompareDefault(Item? x, Item? y)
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

        var bySize = y.SizeOnDisk.CompareTo(x.SizeOnDisk);
        if (bySize != 0)
        {
            return bySize;
        }

        var byName = StringComparer.OrdinalIgnoreCase.Compare(x.Name, y.Name);

        // Names differing only in case are still ordered, so any input order gives the same tree.
        return byName != 0 ? byName : StringComparer.Ordinal.Compare(x.Name, y.Name);
    }
}
