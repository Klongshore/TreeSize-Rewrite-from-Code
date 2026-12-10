namespace SpaceTree.Core.ViewModels;

/// <summary>Rules shared by the commands that act on a selection of Items (Recycle, Permanent Delete).</summary>
public static class SelectionRules
{
    /// <summary>
    /// The selected Items below the Scan Root, minus any inside another selected folder (it goes with it), and minus
    /// paths that differ only in case (the first is kept).
    /// </summary>
    public static List<Item> TopLevel(IReadOnlyList<Item> selection)
    {
        return TopLevelWithCaseTwins(selection).DistinctBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Like <see cref="TopLevel"/> but keeps every Item, including those whose paths differ only in case: they are
    /// separate Items in the tree, even though Windows treats them as one file.
    /// </summary>
    internal static List<Item> TopLevelWithCaseTwins(IReadOnlyList<Item> selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var selected = new HashSet<Item>(selection.Where(i => i.Parent is not null));
        return selected.Where(i => !HasSelectedAncestor(i, selected)).ToList();
    }

    private static bool HasSelectedAncestor(Item item, HashSet<Item> selected)
    {
        for (var parent = item.Parent; parent is not null; parent = parent.Parent)
        {
            if (selected.Contains(parent))
            {
                return true;
            }
        }

        return false;
    }
}
