namespace SpaceTree.Core;

/// <summary>
/// Builds an <see cref="ItemTree"/> from <see cref="ItemRecord"/>s arriving in any order.
/// Records added after <see cref="Build"/> grow the built tree in place, updating every ancestor's totals.
/// Not thread-safe: call it from one thread.
/// </summary>
public sealed class ItemTreeBuilder
{
    private readonly Dictionary<ulong, Item> _itemsById = [];

    /// <summary>Items whose parent hasn't arrived yet, keyed by that parent's Id.</summary>
    private readonly Dictionary<ulong, List<Item>> _waitingForParent = [];

    /// <summary>Built folders whose children were added to or changed total since the last <see cref="SortChangedFolders"/>.</summary>
    private readonly HashSet<Item> _changedFolders = [];

    private Item? _root;
    private ItemTree? _tree;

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
    /// Computes folder totals and sorts every folder's children.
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
        Finish(root);
        _tree = new ItemTree(root);
        return _tree;
    }

    /// <summary>
    /// Re-sorts the children of every built folder that changed since the last call, and returns those folders:
    /// each one gained children, or one of its children's totals changed.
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

    /// <summary>Finishes a subtree that just joined the built tree, and adds its totals to every ancestor.</summary>
    private void AttachToBuiltTree(Item item)
    {
        Finish(item);
        var sizeOnDisk = item.SizeOnDisk;
        var logicalSize = item.LogicalSize;
        for (var ancestor = item.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            ancestor.AddToTotals(sizeOnDisk, logicalSize);
            _changedFolders.Add(ancestor);

            // Totals above an unchanged total don't move, so neither does any sort order above it.
            if (sizeOnDisk == 0 && logicalSize == 0)
            {
                break;
            }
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

    /// <summary>Computes totals and sorts children for every folder in the subtree, post-order.</summary>
    private static void Finish(Item top)
    {
        // Post-order without recursion, so very deep trees can't overflow the stack.
        var stack = new Stack<(Item Item, bool ChildrenDone)>();
        stack.Push((top, false));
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
    }
}
