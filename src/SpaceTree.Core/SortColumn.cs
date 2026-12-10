namespace SpaceTree.Core;

/// <summary>The tree columns Items can be sorted by.</summary>
public enum SortColumn
{
    Name,
    SizeOnDisk,
    LogicalSize,
    PercentOfParent,
    Files,
    Folders,
    LastModified,
}

public enum SortDirection
{
    Ascending,
    Descending,
}
