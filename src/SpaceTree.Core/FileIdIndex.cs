namespace SpaceTree.Core;

/// <summary>
/// The Items of a tree by <see cref="Item.FileId"/>: one per file, several for a file with hard links.
/// Most files have one Item, so a second dictionary holds the few that have more.
/// </summary>
internal sealed class FileIdIndex
{
    private readonly Dictionary<ulong, Item> _single = [];
    private readonly Dictionary<ulong, List<Item>> _several = [];

    public void Add(Item item)
    {
        if (item.FileId == 0)
        {
            return;
        }

        if (_several.TryGetValue(item.FileId, out var items))
        {
            items.Add(item);
        }
        else if (_single.Remove(item.FileId, out var first))
        {
            _several.Add(item.FileId, [first, item]);
        }
        else
        {
            _single.Add(item.FileId, item);
        }
    }

    public void Remove(Item item)
    {
        if (item.FileId == 0)
        {
            return;
        }

        if (_several.TryGetValue(item.FileId, out var items))
        {
            items.Remove(item);
            if (items.Count == 1)
            {
                _several.Remove(item.FileId);
                _single.Add(item.FileId, items[0]);
            }
        }
        else if (_single.TryGetValue(item.FileId, out var only) && ReferenceEquals(only, item))
        {
            _single.Remove(item.FileId);
        }
    }

    /// <summary>A copy of the Items with this FileId, safe to change the tree while going through it.</summary>
    public List<Item> Find(ulong fileId)
    {
        if (_several.TryGetValue(fileId, out var items))
        {
            return [.. items];
        }

        return _single.TryGetValue(fileId, out var item) ? [item] : [];
    }
}
