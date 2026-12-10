namespace SpaceTree.Core.Treemap;

public static class TreemapHitTest
{
    /// <summary>
    /// The deepest box containing the point, or null. Children come after their parents in <paramref name="boxes"/>, and
    /// siblings never overlap, so the last box containing the point is the deepest one.
    /// </summary>
    public static TreemapBox? Find(IReadOnlyList<TreemapBox> boxes, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        for (var i = boxes.Count - 1; i >= 0; i--)
        {
            if (boxes[i].Bounds.Contains(x, y))
            {
                return boxes[i];
            }
        }

        return null;
    }
}
