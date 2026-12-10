namespace SpaceTree.Core;

[Flags]
public enum ItemFlags
{
    None = 0,
    Folder = 1,
    Link = 2,
    Unreadable = 4,
    Compressed = 8,
    Sparse = 16,
    CloudOnly = 32,
}

/// <summary>One Item as reported by a scanner. Ids are unique within one Scan.</summary>
/// <param name="Id">Unique per Scan. Walk Scan: sequential counter (Scan Root = 1).</param>
/// <param name="ParentId">0 for the Scan Root.</param>
/// <param name="Name">The Scan Root's Name is its full path, e.g. "C:\" or "D:\Photos".</param>
/// <param name="SizeOnDisk">Bytes actually allocated; folders report 0 (Core computes totals).</param>
/// <param name="LogicalSize">File length; folders report 0.</param>
/// <param name="LastModifiedUtc">Last write time, UTC.</param>
/// <param name="Flags">What kind of Item this is.</param>
/// <param name="FileId">NTFS file reference for hard-link grouping and Catch-up; 0 = unknown.</param>
public readonly record struct ItemRecord(
    ulong Id,
    ulong ParentId,
    string Name,
    long SizeOnDisk,
    long LogicalSize,
    DateTime LastModifiedUtc,
    ItemFlags Flags,
    ulong FileId);

/// <summary>Receives Items from a scanner. Called from scanner threads, so implementations must be thread-safe.</summary>
public interface IItemSink
{
    void Add(in ItemRecord record);
}

public sealed record ScanRoot(string Path, VolumeInfo Volume);

public sealed record VolumeInfo(
    string RootPath,
    string Label,
    string FileSystem,
    VolumeKind Kind,
    long TotalBytes,
    long FreeBytes,
    string IndexKey);

public enum VolumeKind
{
    Fixed,
    Removable,
    Network,
    CdRom,
    Ram,
    Unknown,
}

/// <summary>Implemented by the Walk Scan and Fast Scan scanners in SpaceTree.Scanners.</summary>
public interface IScanner
{
    Task<ScanOutcome> ScanAsync(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct);
}

public sealed record ScanProgress(long ItemsFound, string? CurrentPath);

/// <param name="Kind">Which kind of Scan ran.</param>
/// <param name="Completed">False when the Scan was cancelled.</param>
/// <param name="Journal">Change-journal position to resume Catch-up from; null when there is none.</param>
public sealed record ScanOutcome(ScanKind Kind, bool Completed, JournalPosition? Journal);

public enum ScanKind
{
    Walk,
    Fast,
}

public sealed record JournalPosition(ulong JournalId, long NextUsn);
