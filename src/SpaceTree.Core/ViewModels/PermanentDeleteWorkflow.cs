using System.Text;

namespace SpaceTree.Core.ViewModels;

/// <summary>
/// Permanent Delete: confirm with the user, delete without the Recycle Bin, take what was deleted out of the tree (totals
/// update with no rescan), and report anything refused or failed in one summary. The Scan Root and drive roots are
/// always refused.
/// </summary>
public sealed class PermanentDeleteWorkflow
{
    private const string ProtectedMessage = "can't permanently delete the Scan Root or a drive root";

    private readonly TreeViewModel _tree;
    private readonly IShellOperations _shell;
    private readonly IUserPrompts _prompts;

    public PermanentDeleteWorkflow(TreeViewModel tree, IShellOperations shell, IUserPrompts prompts)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(prompts);
        _tree = tree;
        _shell = shell;
        _prompts = prompts;
    }

    /// <summary>Runs Permanent Delete on <paramref name="selection"/>.</summary>
    /// <returns>One result per Item acted on or refused; none when the user cancelled.</returns>
    public async Task<IReadOnlyList<RecycleResult>> RunAsync(IReadOnlyList<Item> selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var results = new List<RecycleResult>();

        // TopLevel drops the Scan Root silently; here it is refused out loud, so the user hears why nothing happened.
        foreach (var root in selection.Where(i => i.Parent is null).DistinctBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase))
        {
            results.Add(new RecycleResult(root.FullPath, RecycleOutcome.Refused, ProtectedMessage));
        }

        var deletable = new List<Item>();
        foreach (var item in SelectionRules.TopLevelWithCaseTwins(selection))
        {
            if (IsDriveRoot(item.FullPath))
            {
                results.Add(new RecycleResult(item.FullPath, RecycleOutcome.Refused, ProtectedMessage));
            }
            else
            {
                deletable.Add(item);
            }
        }

        if (results.Count == 0 && deletable.Count == 0)
        {
            return [];
        }

        if (deletable.Count == 0)
        {
            _prompts.ShowSummary(Summary(results));
            return results;
        }

        // Paths that differ only by case name the same file on Windows: send each once, but remove every Item with that path.
        var paths = deletable.Select(i => i.FullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var total = deletable.DistinctBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase).Sum(i => i.CountedSizeOnDisk);
        if (!_prompts.ConfirmPermanentDelete(paths, total))
        {
            return [];
        }

        var shellResults = await _shell.DeletePermanentlyAsync(paths);
        results.AddRange(shellResults);
        var byPath = deletable.ToLookup(i => i.FullPath, StringComparer.OrdinalIgnoreCase);
        var deleted = shellResults
            .Where(r => r.Outcome == RecycleOutcome.Deleted)
            .SelectMany(r => byPath[r.Path])
            .Distinct()
            .ToList();
        _tree.RemoveItems(deleted);

        if (results.Any(r => r.Outcome != RecycleOutcome.Deleted))
        {
            _prompts.ShowSummary(Summary(results));
        }

        return results;
    }

    /// <summary>Maps <paramref name="paths"/> to the tree's Items (ignoring case), then runs Permanent Delete on them.</summary>
    public Task<IReadOnlyList<RecycleResult>> RunOnPathsAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var wanted = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        var found = new List<Item>();
        if (_tree.Tree is { } tree && wanted.Count > 0)
        {
            Collect(tree.Root, wanted, found);
        }

        return RunAsync(found);
    }

    private static void Collect(Item item, HashSet<string> wanted, List<Item> found)
    {
        if (wanted.Contains(item.FullPath))
        {
            found.Add(item);
            return; // Its children go with it.
        }

        foreach (var child in item.Children ?? [])
        {
            Collect(child, wanted, found);
        }
    }

    private static bool IsDriveRoot(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        return !string.IsNullOrEmpty(root)
            && string.Equals(Path.TrimEndingDirectorySeparator(fullPath), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"2 Items deleted. 1 refused: C:\: can't permanently delete… 1 failed: a.txt: the file is open…"</summary>
    internal static string Summary(IReadOnlyList<RecycleResult> results)
    {
        var text = new StringBuilder();
        RecycleWorkflow.Append(text, results, RecycleOutcome.Deleted, "deleted");
        RecycleWorkflow.Append(text, results, RecycleOutcome.Refused, "refused");
        RecycleWorkflow.Append(text, results, RecycleOutcome.Failed, "failed");
        return text.ToString().TrimEnd();
    }
}
