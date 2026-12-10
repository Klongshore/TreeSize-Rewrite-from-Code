namespace SpaceTree.Core.Treemap;

/// <summary>One box of a Treemap: <paramref name="FileTypeKey"/> is null for folders.</summary>
public sealed record TreemapBox(Item Item, TreemapRect Bounds, int Depth, string? FileTypeKey);

/// <summary>
/// The boxes of a Treemap, every parent before its children. <paramref name="Truncated"/> is true when
/// <c>maxBoxes</c> stopped the layout before every box was emitted.
/// </summary>
public sealed record TreemapResult(IReadOnlyList<TreemapBox> Boxes, bool Truncated);
