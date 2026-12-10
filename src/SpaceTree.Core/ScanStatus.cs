namespace SpaceTree.Core;

/// <summary>Where a view model's Scan is.</summary>
public enum ScanStatus
{
    /// <summary>No Scan has started.</summary>
    Idle,

    /// <summary>The Scan is running, or its last records are still being applied.</summary>
    Scanning,

    /// <summary>Every Item was found and applied.</summary>
    Completed,

    /// <summary>The Scan stopped early (cancelled or failed); the tree shows what was found.</summary>
    Cancelled,
}
