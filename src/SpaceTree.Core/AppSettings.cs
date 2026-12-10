namespace SpaceTree.Core;

/// <summary>The tabs the right-hand pane can hold.</summary>
public enum PaneTab
{
    LargestFiles,
    FileTypes,
    Treemap,
}

/// <summary>A Volume that was open in a tab: its Index key and the Scan Root shown.</summary>
public sealed record OpenVolume(string IndexKey, string ScanRootPath);

/// <summary>What the app remembers between runs, saved by <see cref="SettingsStore"/>.</summary>
public sealed record AppSettings
{
    public bool PaneOpen { get; init; } = true;

    /// <summary>The pane's share of the window width, 0.2–0.7 once loaded.</summary>
    public double PaneWidthFraction { get; init; } = 0.35;

    public PaneTab PaneTab { get; init; } = PaneTab.LargestFiles;

    public bool LiveUpdates { get; init; }

    /// <summary>How many files Largest Files lists: 100, 500 or 1000.</summary>
    public int LargestFilesCount { get; init; } = 100;

    public IReadOnlyList<OpenVolume> OpenVolumes { get; init; } = [];

    public string? SelectedIndexKey { get; init; }
}
