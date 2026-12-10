namespace SpaceTree.Core;

/// <summary>Every Item below a Scan Root, with folder totals, sorted by <see cref="ItemOrder.Default"/>. Single-threaded.</summary>
public sealed class ItemTree
{
    private readonly HardLinkGroups _hardLinks;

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

        return displacedCarrier;
    }

    /// <summary>
    /// Removes an Item and everything below it, keeping the totals, lower bounds and hard-link carriers of the
    /// rest of the tree right. Siblings are not re-sorted.
    /// </summary>
    /// <exception cref="ArgumentException">The Item is the Scan Root or not part of this tree.</exception>
    public void Remove(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var parent = item.Parent;
        if (parent is null || !IsInThisTree(parent))
        {
            throw new ArgumentException("Only an Item below this tree's Scan Root can be removed.", nameof(item));
        }

        item.AddToAncestorTotals(-item.CountedSizeOnDisk, -item.CountedLogicalSize);
        var (files, folders) = item.CountedItems;
        item.AddToAncestorCounts(-files, -folders);
        parent.RemoveChild(item);
        parent.RefreshLowerBound();
        parent.RefreshLastModified();
        _hardLinks.Remove(FilesIn(item));
    }

    private bool IsInThisTree(Item item)
    {
        while (item.Parent is not null)
        {
            item = item.Parent;
        }

        return ReferenceEquals(item, Root);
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
