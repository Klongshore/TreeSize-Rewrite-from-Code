using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core;

/// <summary>What the window shows first, decided by <see cref="LaunchCoordinator.Plan"/>.</summary>
public abstract record LaunchPlan
{
    private LaunchPlan()
    {
    }

    /// <summary>No usable Index: let the user choose a Volume or folder.</summary>
    public sealed record ShowPicker : LaunchPlan;

    /// <summary>A Scan Root was given on the command line: Scan it as usual.</summary>
    public sealed record Scan(string ScanRootPath) : LaunchPlan;

    /// <summary>
    /// The last-used Volume's Index, already shown Stale in <paramref name="View"/>. Pass both to
    /// <see cref="LaunchCoordinator.UpdateAsync"/> to replace it with a fresh Scan of <paramref name="ScanRoot"/>.
    /// </summary>
    public sealed record ShowIndex(ScanRoot ScanRoot, TreeViewModel View) : LaunchPlan;
}
