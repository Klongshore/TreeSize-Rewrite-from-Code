namespace SpaceTree.Core.Treemap;

/// <summary>
/// Lays out a Treemap with the squarified algorithm (Bruls, Huizing and van Wijk, 2000): every Item is a box whose area is
/// its Size on Disk, nested inside its folder's box.
/// </summary>
public static class TreemapLayout
{
    private const double FolderInset = 1;

    /// <summary>
    /// Boxes for <paramref name="root"/> and everything below it inside <paramref name="bounds"/>, parents before children.
    /// Items that count for nothing (size 0: hard-link copies, Links) are skipped, as are boxes with a side shorter than
    /// <paramref name="minSide"/>; at <paramref name="maxBoxes"/> boxes the layout stops and the result is Truncated.
    /// </summary>
    public static TreemapResult Compute(Item root, TreemapRect bounds, int maxBoxes = 50_000, double minSide = 3)
    {
        ArgumentNullException.ThrowIfNull(root);
        var boxes = new List<TreemapBox>();
        if (!FitsMinSide(bounds, minSide))
        {
            return new TreemapResult(boxes, false);
        }

        if (maxBoxes <= 0)
        {
            return new TreemapResult(boxes, true);
        }

        boxes.Add(new TreemapBox(root, bounds, 0, KeyOf(root)));
        var truncated = false;
        var work = new Stack<(Item Folder, TreemapRect Bounds, int Depth)>();
        var areas = new List<double>();
        var counted = new List<Item>();
        PushIfFolder(work, root, bounds, 0, minSide);

        while (work.Count > 0 && !truncated)
        {
            var (folder, folderBounds, depth) = work.Pop();
            var inner = folderBounds.Inset(FolderInset);
            counted.Clear();
            long total = 0;

            // Item.Children is kept sorted by Size on Disk, largest first, which is the order squarifying needs.
            foreach (var child in folder.Children!)
            {
                if (child.CountedSizeOnDisk > 0)
                {
                    counted.Add(child);
                    total += child.CountedSizeOnDisk;
                }
            }

            if (counted.Count == 0)
            {
                continue;
            }

            areas.Clear();
            var scale = inner.Width * inner.Height / total;
            foreach (var child in counted)
            {
                areas.Add(child.CountedSizeOnDisk * scale);
            }

            var childDepth = depth + 1;
            Squarify(counted, areas, inner, (child, rect) =>
            {
                if (!FitsMinSide(rect, minSide))
                {
                    return true;
                }

                if (boxes.Count >= maxBoxes)
                {
                    truncated = true;
                    return false;
                }

                boxes.Add(new TreemapBox(child, rect, childDepth, KeyOf(child)));
                PushIfFolder(work, child, rect, childDepth, minSide);
                return true;
            });
        }

        return new TreemapResult(boxes, truncated);
    }

    private static string? KeyOf(Item item) => item.Children is null ? FileTypes.KeyOf(item.Name) : null;

    private static bool FitsMinSide(TreemapRect rect, double minSide) => rect.Width >= minSide && rect.Height >= minSide;

    private static void PushIfFolder(Stack<(Item, TreemapRect, int)> work, Item item, TreemapRect rect, int depth, double minSide)
    {
        if (item.Children is not null && FitsMinSide(rect.Inset(FolderInset), minSide))
        {
            work.Push((item, rect, depth));
        }
    }

    /// <summary>
    /// Places each item (largest first, <paramref name="areas"/> matching) in <paramref name="free"/>, row by row along the
    /// shorter side. <paramref name="place"/> returns false to stop.
    /// </summary>
    private static void Squarify(List<Item> items, List<double> areas, TreemapRect free, Func<Item, TreemapRect, bool> place)
    {
        var start = 0;
        while (start < items.Count)
        {
            var shorter = Math.Min(free.Width, free.Height);
            if (shorter <= 0)
            {
                return;
            }

            var sum = areas[start];
            var max = areas[start];
            var min = areas[start];
            var end = start + 1;
            var worst = Worst(sum, max, min, shorter);
            while (end < items.Count)
            {
                var area = areas[end];
                var nextSum = sum + area;
                var nextWorst = Worst(nextSum, max, area, shorter);
                if (nextWorst > worst)
                {
                    break;
                }

                sum = nextSum;
                min = area;
                worst = nextWorst;
                end++;
            }

            // The row fills a strip of thickness sum / shorter along the shorter side; the last row takes what is left.
            var lastRow = end == items.Count;
            var wide = free.Width >= free.Height;
            var thickness = lastRow ? (wide ? free.Width : free.Height) : Math.Min(sum / shorter, wide ? free.Width : free.Height);
            var offset = 0.0;
            for (var i = start; i < end; i++)
            {
                var length = i == end - 1 ? shorter - offset : areas[i] / sum * shorter;
                var rect = wide
                    ? new TreemapRect(free.X, free.Y + offset, thickness, length)
                    : new TreemapRect(free.X + offset, free.Y, length, thickness);
                if (!place(items[i], rect))
                {
                    return;
                }

                offset += length;
            }

            free = wide
                ? new TreemapRect(free.X + thickness, free.Y, free.Width - thickness, free.Height)
                : new TreemapRect(free.X, free.Y + thickness, free.Width, free.Height - thickness);
            start = end;
        }
    }

    private static double Worst(double sum, double max, double min, double side) =>
        Math.Max(side * side * max / (sum * sum), sum * sum / (side * side * min));
}
