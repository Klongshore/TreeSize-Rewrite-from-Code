namespace SpaceTree.Core;

/// <summary>
/// Builds an <see cref="ItemTree"/> from <see cref="ItemRecord"/>s arriving in any order.
/// Not thread-safe: call it from one thread.
/// </summary>
public sealed class ItemTreeBuilder
{
    private readonly Dictionary<ulong, Item> _itemsById = [];

    /// <summary>Items whose parent hasn't arrived yet, keyed by that parent's Id.</summary>
    private readonly Dictionary<ulong, List<Item>> _waitingForParent = [];

    private Item? _root;

    public void Add(in ItemRecord record)
    {
        if (_itemsById.ContainsKey(record.Id))
        {
            throw new InvalidOperationException($"Item Id {record.Id} was added twice.");
        }

        var item = new Item(record);
        _itemsById.Add(record.Id, item);

        if (record.ParentId == 0)
        {
            if (_root is not null)
            {
                throw new InvalidOperationException($"Items {_root.Id} and {record.Id} both claim to be the Scan Root.");
            }

            _root = item;
        }
        else if (_itemsById.TryGetValue(record.ParentId, out var parent) && parent.IsFolder)
        {
            parent.AddChild(item);
        }
        else
        {
            if (!_waitingForParent.TryGetValue(record.ParentId, out var waiting))
            {
                waiting = [];
                _waitingForParent.Add(record.ParentId, waiting);
            }

            waiting.Add(item);
        }

        if (item.IsFolder && _waitingForParent.Remove(record.Id, out var children))
        {
            foreach (var child in children)
            {
                item.AddChild(child);
            }
        }
    }

    /// <summary>
    /// Groups hard links, computes folder totals and lower bounds, and sorts every folder's children.
    /// Items whose parent never arrived are not part of the tree.
    /// </summary>
    /// <exception cref="InvalidOperationException">No Scan Root (ParentId 0) was added.</exception>
    public ItemTree Build()
    {
        var root = _root ?? throw new InvalidOperationException("No Scan Root (an Item with ParentId 0) was added.");

        // Every hard-link carrier must be known before any total is summed.
        var hardLinks = new HardLinkGroups();
        var unvisited = new Stack<Item>();
        unvisited.Push(root);
        while (unvisited.TryPop(out var next))
        {
            if (next.Children is null)
            {
                hardLinks.Add(next, moveTotals: false);
                continue;
            }

            foreach (var child in next.Children)
            {
                unvisited.Push(child);
            }
        }

        // Post-order without recursion, so very deep trees can't overflow the stack.
        var stack = new Stack<(Item Item, bool ChildrenDone)>();
        stack.Push((root, false));
        while (stack.Count > 0)
        {
            var (item, childrenDone) = stack.Pop();
            if (childrenDone || item.Children is null)
            {
                item.Finish();
                continue;
            }

            stack.Push((item, true));
            foreach (var child in item.Children)
            {
                stack.Push((child, false));
            }
        }

        return new ItemTree(root, hardLinks);
    }
}
