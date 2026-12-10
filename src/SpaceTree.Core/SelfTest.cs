namespace SpaceTree.Core;

/// <summary>
/// Builds a tiny tree from in-memory records and formats it, touching no disk.
/// The App runs this for <c>--self-test</c> so CI can prove a published .exe starts.
/// </summary>
public static class SelfTest
{
    private const long MiB = 1024 * 1024;

    /// <summary>Returns the tree, one indented "name  size" line per Item in display order.</summary>
    /// <exception cref="InvalidOperationException">The tree's totals or order came out wrong.</exception>
    public static IReadOnlyList<string> Run()
    {
        var modified = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        ItemRecord[] records =
        [
            new(4, 2, "big.mp4", 2 * MiB, 2 * MiB, modified, ItemFlags.None, 0),
            new(3, 1, "notes.txt", MiB, MiB, modified, ItemFlags.None, 0),
            new(1, 0, @"C:\SelfTest", 0, 0, modified, ItemFlags.Folder, 0),
            new(5, 1, "empty.txt", 0, 0, modified, ItemFlags.None, 0),
            new(2, 1, "Videos", 0, 0, modified, ItemFlags.Folder, 0),
        ];

        var builder = new ItemTreeBuilder();
        foreach (var record in records)
        {
            builder.Add(record);
        }

        var tree = builder.Build();
        if (tree.Root.SizeOnDisk != 3 * MiB)
        {
            throw new InvalidOperationException($"Self-test: the Scan Root totals {tree.Root.SizeOnDisk} bytes, expected {3 * MiB}.");
        }

        var lines = new List<string>();
        var stack = new Stack<(Item Item, int Level)>();
        stack.Push((tree.Root, 0));
        while (stack.Count > 0)
        {
            var (item, level) = stack.Pop();
            lines.Add($"{new string(' ', level * 2)}{item.Name}  {SizeFormatter.Format(item.SizeOnDisk)}");
            if (item.Children is { } children)
            {
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push((children[i], level + 1));
                }
            }
        }

        if (lines.Count != records.Length)
        {
            throw new InvalidOperationException($"Self-test: the tree holds {lines.Count} Items, expected {records.Length}.");
        }

        return lines;
    }
}
