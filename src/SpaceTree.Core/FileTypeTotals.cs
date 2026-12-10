namespace SpaceTree.Core;

/// <summary>Files and Size on Disk per File Type below a root; Links and hard-link copies don't count.</summary>
internal static class FileTypeTotals
{
    /// <summary>One pass over the tree, keyed by <see cref="FileTypes.KeyOf"/> (lower case).</summary>
    public static Dictionary<string, (long Files, long Size)> Sum(Item root)
    {
        var totals = new Dictionary<string, (long Files, long Size)>(StringComparer.OrdinalIgnoreCase);
        var lookup = totals.GetAlternateLookup<ReadOnlySpan<char>>();
        var stack = new Stack<Item>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            if (item.Children is { } children)
            {
                foreach (var child in children)
                {
                    stack.Push(child);
                }

                continue;
            }

            if (item.Flags.HasFlag(ItemFlags.Link) || item.HardLinkCarrier is not null)
            {
                continue;
            }

            // Looked up by span so that a file allocates nothing; a type's key is made once, when it is first seen.
            var extension = FileTypes.ExtensionOf(item.Name);
            if (lookup.TryGetValue(extension, out var total))
            {
                lookup[extension] = (total.Files + 1, total.Size + item.SizeOnDisk);
            }
            else
            {
                totals[extension.ToString().ToLowerInvariant()] = (1, item.SizeOnDisk);
            }
        }

        return totals;
    }

    /// <summary>The types by Size on Disk, largest first, ties by key.</summary>
    public static IEnumerable<KeyValuePair<string, (long Files, long Size)>> Ranked(Dictionary<string, (long Files, long Size)> totals) =>
        totals.OrderByDescending(t => t.Value.Size).ThenBy(t => t.Key, StringComparer.Ordinal);
}
