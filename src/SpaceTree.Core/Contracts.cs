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

/// <summary>
/// Catch-up input: the CURRENT state of one NTFS file, read after the change journal said it changed.
/// </summary>
/// <param name="FileId">The file reference (48-bit record number and 16-bit sequence number) the journal reported.</param>
/// <param name="Exists">False when the file is gone (its record is free or reused for another file).</param>
/// <param name="Names">One per hard link, except DOS short names: the parent folder's file reference and the name.</param>
public sealed record FileState(
    ulong FileId,
    bool Exists,
    IReadOnlyList<(ulong ParentFileId, string Name)> Names,
    long SizeOnDisk,
    long LogicalSize,
    DateTime LastModifiedUtc,
    ItemFlags Flags);

/// <summary>What <c>FSCTL_QUERY_USN_JOURNAL</c> reports about a Volume's change journal.</summary>
/// <param name="JournalId">Changes when the journal is deleted and created again.</param>
/// <param name="FirstUsn">The oldest USN still in the journal.</param>
/// <param name="NextUsn">The USN the next change gets.</param>
public sealed record JournalInfo(ulong JournalId, long FirstUsn, long NextUsn);

/// <summary>The files the change journal recorded changes for between two positions.</summary>
/// <param name="FileIds">Each changed file's reference, once.</param>
/// <param name="CreatedFileIds">The files among them that were created in that time.</param>
/// <param name="ParentFileIds">
/// The folders those files were in (as the journal records say), once each. A folder's own date changes when something in
/// it is created, deleted or renamed, which the journal doesn't record for the folder itself. Null for none.
/// </param>
public sealed record JournalChanges(IReadOnlyList<ulong> FileIds, IReadOnlySet<ulong> CreatedFileIds, IReadOnlyList<ulong>? ParentFileIds = null);

/// <summary>
/// An NTFS Volume's change journal and Master File Table, as a Catch-up reads them. Implemented in SpaceTree.Scanners;
/// faked in Core tests. Methods may be called from a background thread.
/// </summary>
public interface IChangeJournal : IDisposable
{
    /// <returns>The journal's state; null when the Volume has no active journal.</returns>
    JournalInfo? Query();

    /// <summary>The distinct files with a change from <paramref name="from"/> up to <paramref name="untilUsn"/>.</summary>
    /// <returns>Null when the journal no longer holds <paramref name="from"/> (it overflowed).</returns>
    JournalChanges? ReadChanges(JournalPosition from, long untilUsn);

    /// <summary>The current state of each file, in the same order.</summary>
    IReadOnlyList<FileState> ReadStates(IReadOnlyList<ulong> fileIds);
}
