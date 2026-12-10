namespace SpaceTree.Core;

/// <summary>
/// What a Filter finds in a tree, worked out in one depth-first pass: the matching Items, the Items to show (the matches,
/// every folder above a match, and the Scan Root), how many matches lie below each shown folder, and the size of the matches.
/// </summary>
public sealed class FilterResult
{
    private FilterResult(
        HashSet<Item> matches,
        HashSet<Item> visible,
        Dictionary<Item, int> matchCounts,
        long topLevelSizeOnDisk)
    {
        Matches = matches;
        Visible = visible;
        MatchCounts = matchCounts;
        TopLevelSizeOnDisk = topLevelSizeOnDisk;
    }

    /// <summary>Every Item except the Scan Root whose name matches.</summary>
    public HashSet<Item> Matches { get; }

    /// <summary>The matches, every ancestor of a match, and the Scan Root.</summary>
    public HashSet<Item> Visible { get; }

    /// <summary>For each visible folder, the number of matches below it (not counting the folder itself).</summary>
    public Dictionary<Item, int> MatchCounts { get; }

    /// <summary>
    /// The Size on Disk of the matches that have no matching ancestor, so nothing is counted twice; a hard link that doesn't
    /// carry the size counts as 0.
    /// </summary>
    public long TopLevelSizeOnDisk { get; }

    /// <summary>Filters the tree below <paramref name="root"/>, which is shown but never matched.</summary>
    public static FilterResult Compute(Item root, FilterMatcher matcher)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(matcher);

        // Pre-order with an explicit stack (trees can be very deep): every Item comes after its parent.
        var items = new List<Item>();
        var parents = new List<int>();
        var stack = new Stack<(Item Item, int Parent)>();
        stack.Push((root, -1));
        while (stack.TryPop(out var frame))
        {
            var index = items.Count;
            items.Add(frame.Item);
            parents.Add(frame.Parent);
            if (frame.Item.Children is { } children)
            {
                foreach (var child in children)
                {
                    stack.Push((child, index));
                }
            }
        }

        var count = items.Count;
        var isMatch = new bool[count];
        var hasMatchingAncestor = new bool[count];
        long topLevelSize = 0;
        for (var i = 1; i < count; i++)
        {
            var parent = parents[i];
            hasMatchingAncestor[i] = parent > 0 && (isMatch[parent] || hasMatchingAncestor[parent]);
            if (matcher.IsMatch(items[i].Name))
            {
                isMatch[i] = true;
                if (!hasMatchingAncestor[i])
                {
                    topLevelSize += items[i].CountedSizeOnDisk;
                }
            }
        }

        // Children come after their parent, so going backwards finishes every Item before its parent needs its total.
        var below = new int[count];
        for (var i = count - 1; i > 0; i--)
        {
            below[parents[i]] += below[i] + (isMatch[i] ? 1 : 0);
        }

        // Sized up front: growing a set of a million Items rehashes it again and again.
        int matchTotal = 0, visibleTotal = 0, folderTotal = 0;
        for (var i = 0; i < count; i++)
        {
            if (isMatch[i])
            {
                matchTotal++;
            }

            if (i == 0 || isMatch[i] || below[i] > 0)
            {
                visibleTotal++;
                if (items[i].Children is not null)
                {
                    folderTotal++;
                }
            }
        }

        var matches = new HashSet<Item>(matchTotal);
        var visible = new HashSet<Item>(visibleTotal);
        var matchCounts = new Dictionary<Item, int>(folderTotal);
        for (var i = 0; i < count; i++)
        {
            if (isMatch[i])
            {
                matches.Add(items[i]);
            }

            if (i == 0 || isMatch[i] || below[i] > 0)
            {
                visible.Add(items[i]);
                if (items[i].Children is not null)
                {
                    matchCounts[items[i]] = below[i];
                }
            }
        }

        return new FilterResult(matches, visible, matchCounts, topLevelSize);
    }
}
