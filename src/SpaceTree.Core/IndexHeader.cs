namespace SpaceTree.Core;

/// <summary>What an Index file says about the Scan it holds.</summary>
/// <param name="IndexKey">Identifies the Volume: <c>{FileSystem}-{serial:X}</c>. Also the file name.</param>
/// <param name="ScanRootPath">The Scan Root the tree starts at.</param>
/// <param name="ScanKind">Which kind of Scan produced the tree.</param>
/// <param name="ScannedAtUtc">When the Scan completed.</param>
/// <param name="Journal">Change-journal position to resume Catch-up from; null when there is none.</param>
/// <param name="ItemCount">Number of Items in the tree. <see cref="IndexStore.Save"/> writes the tree's real count.</param>
public sealed record IndexHeader(
    string IndexKey,
    string ScanRootPath,
    ScanKind ScanKind,
    DateTime ScannedAtUtc,
    JournalPosition? Journal,
    long ItemCount);
