using System.Text;

namespace SpaceTree.Core.Export;

/// <summary>One Item of a tree export, copied out of the tree so it can be written on another thread.</summary>
public readonly record struct TreeExportRow(
    string Path,
    string Name,
    bool IsFolder,
    long SizeOnDisk,
    long LogicalSize,
    long Files,
    long Folders,
    DateTime LastModifiedUtc,
    string Flags);

/// <summary>
/// A copy of a folder's Items for export. Built on the UI thread (only it may touch an <see cref="ItemTree"/>);
/// the rows can then be written anywhere.
/// </summary>
public sealed class TreeExportSnapshot
{
    private TreeExportSnapshot(List<TreeExportRow> rows) => Rows = rows;

    /// <summary>Parents before children; each folder's children in <see cref="ItemOrder.Default"/> order.</summary>
    public IReadOnlyList<TreeExportRow> Rows { get; }

    /// <summary>Walks depth-first from <paramref name="root"/> (included); files are left out when <paramref name="foldersOnly"/>.</summary>
    public static TreeExportSnapshot Create(Item root, bool foldersOnly)
    {
        ArgumentNullException.ThrowIfNull(root);
        var rows = new List<TreeExportRow>();
        var stack = new Stack<(Item Item, string Path)>();
        stack.Push((root, root.FullPath));
        while (stack.Count > 0)
        {
            var (item, path) = stack.Pop();
            var isFolder = item.Flags.HasFlag(ItemFlags.Folder);
            rows.Add(new TreeExportRow(
                path,
                item.Name,
                isFolder,
                item.SizeOnDisk,
                item.LogicalSize,
                item.Files,
                item.Folders,
                item.LastModifiedUtc,
                FlagsOf(item)));

            if (item.Children is not { } children)
            {
                continue;
            }

            var prefix = path.EndsWith('\\') ? path : path + '\\';
            for (var i = children.Count - 1; i >= 0; i--)
            {
                var child = children[i];
                if (foldersOnly && !child.Flags.HasFlag(ItemFlags.Folder))
                {
                    continue;
                }

                stack.Push((child, prefix + child.Name));
            }
        }

        return new TreeExportSnapshot(rows);
    }

    private static string FlagsOf(Item item)
    {
        var flags = new StringBuilder();
        void Add(bool present, string name)
        {
            if (!present)
            {
                return;
            }

            if (flags.Length > 0)
            {
                flags.Append(';');
            }

            flags.Append(name);
        }

        Add(item.Flags.HasFlag(ItemFlags.Unreadable), "Unreadable");
        Add(item.Flags.HasFlag(ItemFlags.Link), "Link");
        Add(item.Flags.HasFlag(ItemFlags.CloudOnly), "CloudOnly");
        Add(item.Flags.HasFlag(ItemFlags.Compressed), "Compressed");
        Add(item.Flags.HasFlag(ItemFlags.Sparse), "Sparse");
        Add(item.HardLinkCarrier is not null, "HardLinkCopy");
        Add(item.IsLowerBound, "LowerBound");
        return flags.ToString();
    }
}
