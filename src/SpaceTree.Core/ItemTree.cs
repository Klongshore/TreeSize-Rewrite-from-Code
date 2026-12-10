namespace SpaceTree.Core;

/// <summary>Every Item below a Scan Root, with folder totals, sorted by <see cref="ItemOrder.Default"/>. Single-threaded.</summary>
public sealed class ItemTree
{
    internal ItemTree(Item root)
    {
        Root = root;
    }

    /// <summary>The Scan Root.</summary>
    public Item Root { get; }
}
