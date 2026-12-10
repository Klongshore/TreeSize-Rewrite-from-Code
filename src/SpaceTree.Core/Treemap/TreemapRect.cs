namespace SpaceTree.Core.Treemap;

/// <summary>A rectangle in treemap coordinates: X and Y are the top-left corner.</summary>
public readonly record struct TreemapRect(double X, double Y, double Width, double Height)
{
    /// <summary>True when the point is inside; the left and top edges count, the right and bottom edges don't, so neighbours never both contain a point.</summary>
    public bool Contains(double x, double y) => x >= X && x < X + Width && y >= Y && y < Y + Height;

    /// <summary>The rectangle shrunk by <paramref name="d"/> on every side; never negative in size.</summary>
    public TreemapRect Inset(double d) => new(X + d, Y + d, Math.Max(0, Width - 2 * d), Math.Max(0, Height - 2 * d));
}
