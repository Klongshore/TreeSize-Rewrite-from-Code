namespace SpaceTree.Core;

/// <summary>
/// Builds an <see cref="ItemTree"/> from <see cref="ItemRecord"/>s arriving in any order.
/// Records added after <see cref="Build"/> grow the built tree in place, keeping every ancestor's totals,
/// lower bounds and hard-link carriers right.
/// Not thread-safe: call it from one thread.
/// </summary>
public sealed class ItemTreeBuilder
{
    private readonly Dictionary<ulong, Item> _itemsById;

    /// <summary>Items whose parent hasn't arrived yet, keyed by that parent's Id.</summary>
    private readonly Dictionary<ulong, List<Item>> _waitingForParent = [];

    /// <summary>
    /// Built Items that changed since the last <see cref="SortChangedFolders"/>: folders that gained children or
    /// whose totals or lower bound changed, and hard links that stopped being their group's carrier.
    /// </summary>
    private readonly HashSet<Item> _changedFolders = [];

    private Item? _root;
    private ItemTree? _tree;

    public ItemTreeBuilder()
        : this(0)
    {
    }

    /// <param name="capacity">How many Items are expected; sizing for them up front avoids rehashing.</param>
    public ItemTreeBuilder(int capacity)
    {
        _itemsById = new Dictionary<ulong, Item>(Math.Max(capacity, 0));
    }

    /// <summary>True once the Scan Root (ParentId 0) has been added.</summary>
    internal bool HasRoot => _root is not null;

    public void Add(in ItemRecord record)
    {
        if (_itemsById.ContainsKey(record.Id))
        {
            throw new InvalidOperationException($"Item Id {record.Id} was added twice.");
        }

        if (record.ParentId == 0 && _root is not null)
        {
            throw new InvalidOperationException($"Items {_root.Id} and {record.Id} both claim to be the Scan Root.");
        }

        var item = new Item(record);
        _itemsById.Add(record.Id, item);

        if (item.IsFolder && _waitingForParent.Remove(record.Id, out var children))
        {
            foreach (var child in children)
            {
                item.AddChild(child);
            }
        }

        if (record.ParentId == 0)
        {
            _root = item;
        }
        else if (_itemsById.TryGetValue(record.ParentId, out var parent) && parent.IsFolder)
        {
            parent.AddChild(item);
            if (_tree is not null && IsInTree(parent))
            {
                AttachToBuiltTree(item);
            }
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
    }

    /// <summary>
    /// Groups hard links, computes folder totals and lower bounds, and sorts every folder's children.
    /// Items whose parent never arrived are not part of the tree.
    /// Calling it again returns the same tree, with any folders changed since sorted again.
    /// </summary>
    /// <exception cref="InvalidOperationException">No Scan Root (ParentId 0) was added.</exception>
    public ItemTree Build()
    {
        if (_tree is not null)
        {
            // Sorted without being forgotten: SortChangedFolders still reports them to the view model.
            foreach (var folder in _changedFolders)
            {
                folder.SortChildren();
            }

            return _tree;
        }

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

        _tree = new ItemTree(root, hardLinks);
        return _tree;
    }

    /// <summary>
    /// Re-sorts the children of every built folder that changed since the last call, and returns the changed Items:
    /// folders that gained children or whose totals or lower bound changed, and hard links that stopped being
    /// their group's carrier.
    /// </summary>
    internal IReadOnlySet<Item> SortChangedFolders()
    {
        var changed = new HashSet<Item>(_changedFolders);
        _changedFolders.Clear();
        foreach (var folder in changed)
        {
            folder.SortChildren();
        }

        return changed;
    }

    /// <summary>
    /// Attaches a subtree that just joined the built tree one Item at a time, parents first, through
    /// <see cref="ItemTree.OnAttached"/>, so hard-link carriers, totals and lower bounds stay right.
    /// </summary>
    private void AttachToBuiltTree(Item top)
    {
        var tree = _tree!;
        MarkChanged(top.Parent);
        var pending = new Stack<Item>();
        pending.Push(top);
        while (pending.TryPop(out var item))
        {
            // OnAttached takes a folder before its children: detach any that arrived early, and re-attach after.
            List<Item>? children = item.Children is { Count: > 0 } ? [.. item.Children] : null;
            if (children is not null)
            {
                foreach (var child in children)
                {
                    item.RemoveChild(child);
                }
            }

            var displacedCarrier = tree.OnAttached(item);
            if (displacedCarrier is not null)
            {
                _changedFolders.Add(displacedCarrier);
                MarkChanged(displacedCarrier.Parent);
            }

            if (children is null)
            {
                continue;
            }

            foreach (var child in children)
            {
                item.AddChild(child);
                pending.Push(child);
            }
        }

        // The folders below the top are new and have no rows yet, so they are sorted here rather than reported.
        var folders = new Stack<Item>();
        folders.Push(top);
        while (folders.TryPop(out var folder))
        {
            if (folder.Children is null)
            {
                continue;
            }

            folder.SortChildren();
            foreach (var child in folder.Children)
            {
                folders.Push(child);
            }
        }
    }

    /// <summary>Records the folder and every folder above it as changed.</summary>
    private void MarkChanged(Item? folder)
    {
        for (; folder is not null; folder = folder.Parent)
        {
            _changedFolders.Add(folder);
        }
    }

    /// <summary>Whether the folder hangs below the Scan Root, rather than below an Item still waiting for its parent.</summary>
    private bool IsInTree(Item folder)
    {
        var top = folder;
        while (top.Parent is not null)
        {
            top = top.Parent;
        }

        return ReferenceEquals(top, _root);
    }
}
