using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core;

/// <summary>A tab reopened at launch: its Scan Root, its Index shown Stale in <paramref name="View"/>, and the Index's header.</summary>
public sealed record RestoredTab(ScanRoot ScanRoot, TreeViewModel View, IndexHeader Header);

/// <summary>What the window shows at launch, decided by <see cref="LaunchCoordinator.PlanSession"/>.</summary>
/// <param name="Tabs">The tabs to reopen, in saved order. Empty when nothing was restored.</param>
/// <param name="SelectedIndexKey">The tab to select: the remembered one if it was restored, else the first. Null when no tab is restored.</param>
/// <param name="NotRestored">Saved Volumes that weren't restored (absent, or no usable Index): remembered so they aren't forgotten.</param>
/// <param name="FallbackPlan">Today's launch plan, used when <paramref name="Tabs"/> is empty; null when tabs were restored.</param>
public sealed record SessionPlan(
    IReadOnlyList<RestoredTab> Tabs,
    string? SelectedIndexKey,
    IReadOnlyList<OpenVolume> NotRestored,
    LaunchPlan? FallbackPlan)
{
    /// <summary>The tabs in the order to update them: the selected one first, then the rest from left to right.</summary>
    public IReadOnlyList<RestoredTab> UpdateOrder =>
        [.. Tabs.Where(t => t.ScanRoot.Volume.IndexKey == SelectedIndexKey), .. Tabs.Where(t => t.ScanRoot.Volume.IndexKey != SelectedIndexKey)];
}
