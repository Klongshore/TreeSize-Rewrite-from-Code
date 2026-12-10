using System.Text;

namespace SpaceTree.Core.ViewModels;

/// <summary>
/// Recycle: confirm the selection with the user, move it to the Recycle Bin, take what was recycled out of the tree
/// (totals update with no rescan), and report anything refused or failed in one summary.
/// </summary>
public sealed class RecycleWorkflow
{
    private readonly TreeViewModel _tree;
    private readonly IShellOperations _shell;
    private readonly IUserPrompts _prompts;
    private readonly PermanentDeleteWorkflow? _permanentDelete;

    /// <param name="permanentDelete">Offered for Items the Recycle Bin refused; null when Permanent Delete isn't available.</param>
    public RecycleWorkflow(TreeViewModel tree, IShellOperations shell, IUserPrompts prompts, PermanentDeleteWorkflow? permanentDelete = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(prompts);
        _tree = tree;
        _shell = shell;
        _prompts = prompts;
        _permanentDelete = permanentDelete;
    }

    /// <summary>Runs Recycle on <paramref name="selection"/>.</summary>
    /// <returns>The results from the Recycle Bin, or none when the user cancelled or nothing could be recycled.</returns>
    public async Task<IReadOnlyList<RecycleResult>> RunAsync(IReadOnlyList<Item> selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var items = SelectionRules.TopLevelWithCaseTwins(selection);
        if (items.Count == 0)
        {
            return [];
        }

        // Paths that differ only by case name the same file on Windows: send each once.
        var paths = items.Select(i => i.FullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var total = items.DistinctBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase).Sum(i => i.CountedSizeOnDisk);
        if (!_prompts.ConfirmRecycle(paths, total))
        {
            return [];
        }

        var results = await _shell.RecycleAsync(paths);
        var byPath = items.ToLookup(i => i.FullPath, StringComparer.OrdinalIgnoreCase);
        var recycled = results
            .Where(r => r.Outcome == RecycleOutcome.Recycled)
            .SelectMany(r => byPath[r.Path])
            .Distinct()
            .ToList();
        _tree.RemoveItems(recycled);

        if (results.Any(r => r.Outcome != RecycleOutcome.Recycled))
        {
            var refused = results.Where(r => r.Outcome == RecycleOutcome.Refused).Select(r => r.Path).ToList();
            var choice = _prompts.ShowRecycleSummary(Summary(results), _permanentDelete is null ? 0 : refused.Count);
            if (choice == RecycleSummaryChoice.DeleteRefusedPermanently && _permanentDelete is not null && refused.Count > 0)
            {
                await _permanentDelete.RunOnPathsAsync(refused);
            }
        }

        return results;
    }

    /// <summary>"2 Items recycled. 1 refused: D:\vm.vhdx: too big… 1 failed: report.xlsx: the file is open…"</summary>
    internal static string Summary(IReadOnlyList<RecycleResult> results)
    {
        var text = new StringBuilder();
        Append(text, results, RecycleOutcome.Recycled, "recycled");
        Append(text, results, RecycleOutcome.Refused, "refused");
        Append(text, results, RecycleOutcome.Failed, "failed");
        return text.ToString().TrimEnd();
    }

    internal static void Append(StringBuilder text, IReadOnlyList<RecycleResult> results, RecycleOutcome outcome, string verb)
    {
        var matching = results.Where(r => r.Outcome == outcome).ToList();
        if (matching.Count == 0)
        {
            return;
        }

        text.Append(matching.Count).Append(matching.Count == 1 ? " Item " : " Items ").Append(verb);
        if (outcome is RecycleOutcome.Recycled or RecycleOutcome.Deleted)
        {
            text.Append(".\n");
            return;
        }

        text.Append(":\n");
        foreach (var result in matching)
        {
            text.Append("  ").Append(result.Path).Append(": ").Append(result.Message ?? "unknown reason").Append('\n');
        }
    }
}
