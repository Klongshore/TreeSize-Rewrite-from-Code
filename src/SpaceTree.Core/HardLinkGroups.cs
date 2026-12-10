namespace SpaceTree.Core;

/// <summary>
/// Files sharing a non-zero FileId: the hard links of one file. Exactly one member of each group, the carrier,
/// counts toward folder totals: the one with the smallest full path (ordinal, case-insensitive). The others
/// point at it through <see cref="Item.HardLinkCarrier"/> and add 0. Single-threaded, like the tree.
/// </summary>
internal sealed class HardLinkGroups
{
    /// <summary>Files whose FileId has been seen once so far: not (yet) a group.</summary>
    private readonly Dictionary<ulong, Item> _single = [];

    /// <summary>Groups with 2 or more members.</summary>
    private readonly Dictionary<ulong, List<Item>> _groups = [];

    /// <summary>
    /// Adds a file that is attached to the tree. If it takes over as carrier and <paramref name="moveTotals"/> is
    /// set, the old carrier's size is taken out of the totals above it. The new file's own share (its size if it
    /// is the carrier, otherwise 0) is left to the caller. Files that can't be hard links are ignored.
    /// </summary>
    /// <returns>The carrier the file took over from, or null if the carrier didn't change.</returns>
    public Item? Add(Item file, bool moveTotals)
    {
        if (!file.CanBeHardLinked)
        {
            return null;
        }

        var fileId = file.FileId;
        if (_groups.TryGetValue(fileId, out var members))
        {
            members.Add(file);
            var carrier = members[0].HardLinkCarrier ?? members[0];
            if (IsBefore(file, carrier))
            {
                if (moveTotals)
                {
                    carrier.AddToAncestorTotals(-carrier.SizeOnDisk, -carrier.LogicalSize);
                }

                SetCarrier(members, file);
                return carrier;
            }

            file.HardLinkCarrier = carrier;
        }
        else if (_single.Remove(fileId, out var first))
        {
            members = [first, file];
            _groups.Add(fileId, members);
            if (IsBefore(file, first))
            {
                if (moveTotals)
                {
                    first.AddToAncestorTotals(-first.SizeOnDisk, -first.LogicalSize);
                }

                SetCarrier(members, file);
                return first;
            }

            file.HardLinkCarrier = first;
        }
        else
        {
            _single.Add(fileId, file);
        }

        return null;
    }

    /// <summary>
    /// Removes files that were already detached from the tree, with their share already taken out of the totals.
    /// Where a group loses its carrier, the remaining member with the smallest path becomes the carrier and its
    /// size is added to the totals above it.
    /// </summary>
    /// <returns>The members that became their group's carrier.</returns>
    public List<Item> Remove(IReadOnlyCollection<Item> files)
    {
        var newCarriers = new List<Item>();
        var touched = new HashSet<ulong>();
        foreach (var file in files)
        {
            if (!file.CanBeHardLinked)
            {
                continue;
            }

            if (_groups.TryGetValue(file.FileId, out var members))
            {
                members.Remove(file);
                touched.Add(file.FileId);
            }
            else if (_single.TryGetValue(file.FileId, out var single) && ReferenceEquals(single, file))
            {
                _single.Remove(file.FileId);
            }

            file.HardLinkCarrier = null;
        }

        foreach (var fileId in touched)
        {
            var members = _groups[fileId];
            var oldCarrier = members.Find(m => m.HardLinkCarrier is null);
            if (members.Count < 2)
            {
                _groups.Remove(fileId);
                if (members.Count == 1)
                {
                    _single.Add(fileId, members[0]);
                }
            }

            if (members.Count == 0 || oldCarrier is not null)
            {
                continue;
            }

            var newCarrier = members[0];
            foreach (var member in members)
            {
                if (IsBefore(member, newCarrier))
                {
                    newCarrier = member;
                }
            }

            SetCarrier(members, newCarrier);
            newCarrier.AddToAncestorTotals(newCarrier.SizeOnDisk, newCarrier.LogicalSize);
            newCarriers.Add(newCarrier);
        }

        return newCarriers;
    }

    private static void SetCarrier(List<Item> members, Item carrier)
    {
        foreach (var member in members)
        {
            member.HardLinkCarrier = ReferenceEquals(member, carrier) ? null : carrier;
        }
    }

    /// <summary>Smallest full path first: ordinal, case-insensitive; paths differing only in case are ordered ordinally.</summary>
    private static bool IsBefore(Item x, Item y)
    {
        string xPath = x.FullPath, yPath = y.FullPath;
        var byPath = string.Compare(xPath, yPath, StringComparison.OrdinalIgnoreCase);
        return (byPath != 0 ? byPath : string.CompareOrdinal(xPath, yPath)) < 0;
    }
}
