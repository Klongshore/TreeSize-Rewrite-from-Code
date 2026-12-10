namespace SpaceTree.Core.ViewModels;

/// <summary>
/// The decisions behind the real Windows right-click menu, kept free of Windows APIs: whether the selection allows
/// it, which shell verbs are taken out, and which folders to Refresh after a shell command.
/// </summary>
public static class ShellMenuPolicy
{
    private static readonly char[] Separators = ['\\', '/'];

    /// <summary>
    /// The folder every path sits directly in, or null when there is none: no paths, paths in different folders
    /// (the Windows menu can't be built), or a path with no parent (a Volume root, a share root).
    /// </summary>
    public static string? SharedParent(IReadOnlyCollection<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        string? shared = null;
        foreach (var path in paths)
        {
            if (ParentOf(path) is not { } parent)
            {
                return null;
            }

            if (shared is null)
            {
                shared = parent;
            }
            else if (!string.Equals(shared, parent, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return shared;
    }

    /// <summary>True for the shell verbs the app takes off the Windows menu: only <c>delete</c>, so Recycle is the one way to delete.</summary>
    public static bool IsRemovedVerb(string? verb) => string.Equals(verb, "delete", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The folders to Refresh after a command from the Windows menu ran on <paramref name="paths"/>: each distinct
    /// parent folder, in order. A path with no parent (a Volume root) is refreshed itself.
    /// </summary>
    public static IReadOnlyList<string> RefreshTargets(IReadOnlyCollection<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new List<string>();
        foreach (var path in paths)
        {
            var target = ParentOf(path) ?? path;
            if (seen.Add(target))
            {
                targets.Add(target);
            }
        }

        return targets;
    }

    /// <summary>The parent folder of <paramref name="path"/>, or null for a drive root or a UNC share root. Works on any OS.</summary>
    private static string? ParentOf(string path)
    {
        var trimmed = path.TrimEnd(Separators);
        var cut = trimmed.LastIndexOfAny(Separators);
        if (cut < 0)
        {
            return null;
        }

        var parent = trimmed[..cut];
        if (parent.Length == 2 && parent[1] == ':')
        {
            return parent + "\\"; // "C:" -> "C:\"
        }

        // "\\server\share" is a root; "\\server" has no folders in it.
        if (parent.StartsWith(@"\\", StringComparison.Ordinal) && parent.Count(c => c == '\\') < 3)
        {
            return null;
        }

        return parent.Length == 0 ? null : parent;
    }
}
