using System.Runtime.InteropServices;
using SpaceTree.Core;
using static SpaceTree.Scanners.NativeMethods;

namespace SpaceTree.Scanners;

/// <summary>
/// A Walk Scan: lists the Scan Root folder by folder. Works on any Volume without admin rights.
/// Single-threaded for now; runs on a thread-pool thread so callers never block.
/// </summary>
public sealed class WalkScanner : IScanner
{
    private const ulong ScanRootId = 1;

    public Task<ScanOutcome> ScanAsync(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(sink);
        return Task.Run(() => Scan(root, sink, progress, ct), CancellationToken.None);
    }

    private static ScanOutcome Scan(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root.Path));
        var lister = new DirectoryLister(rootPath);
        var entries = new List<DirectoryEntry>();
        var pending = new Stack<PendingFolder>();
        pending.Push(new PendingFolder(rootPath, ScanRootId, 0, rootPath, ScanRootLastModifiedUtc(rootPath), FileId: 0));
        var nextId = ScanRootId + 1;
        long itemsFound = 0;

        while (pending.TryPop(out var folder))
        {
            if (ct.IsCancellationRequested)
            {
                return new ScanOutcome(ScanKind.Walk, Completed: false, Journal: null);
            }

            entries.Clear();
            var readable = lister.List(folder.Path, entries, out var ownLastWriteUtc) == 0;

            // A folder is reported once we know whether it could be read, so Unreadable is never a second record.
            sink.Add(new ItemRecord(
                folder.Id,
                folder.ParentId,
                folder.Name,
                0,
                0,
                ownLastWriteUtc ?? folder.LastModifiedUtc,
                readable ? ItemFlags.Folder : ItemFlags.Folder | ItemFlags.Unreadable,
                folder.FileId));
            itemsFound++;
            if (!readable)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                var id = nextId++;
                if (entry.IsFolder && !entry.IsLink)
                {
                    pending.Push(new PendingFolder(Path.Join(folder.Path, entry.Name), id, folder.Id, entry.Name, entry.LastModifiedUtc, entry.FileId));
                    continue;
                }

                // Junctions and symbolic links become Link Items and are never entered.
                sink.Add(ToRecord(entry, id, folder.Id, folder.Path, CompressedFileSize));
                itemsFound++;
            }

            progress?.Report(new ScanProgress(itemsFound, folder.Path));
        }

        return new ScanOutcome(ScanKind.Walk, Completed: true, Journal: null);
    }

    /// <summary>
    /// The record for an entry that is not entered: a file or a Link. A Link has size 0. A compressed or sparse
    /// file's Size on Disk comes from <paramref name="compressedFileSize"/>, given the file's full path (null when
    /// it can't be read). A
    /// cloud-only file keeps the listing's sizes and <paramref name="compressedFileSize"/> is never called, so
    /// nothing can make OneDrive download it.
    /// </summary>
    internal static ItemRecord ToRecord(
        in DirectoryEntry entry, ulong id, ulong parentId, string folderPath, Func<string, long?> compressedFileSize)
    {
        if (entry.IsFolder || entry.IsLink)
        {
            // Folders report 0: Core computes their totals. Links are never followed, so they have no size.
            var flags = (entry.IsFolder ? ItemFlags.Folder : ItemFlags.None) | (entry.IsLink ? ItemFlags.Link : ItemFlags.None);
            return new ItemRecord(id, parentId, entry.Name, 0, 0, entry.LastModifiedUtc, flags, entry.FileId);
        }

        var fileFlags = ItemFlags.None;
        var sizeOnDisk = entry.SizeOnDisk;
        if (Has(entry, FILE_ATTRIBUTE_COMPRESSED))
        {
            fileFlags |= ItemFlags.Compressed;
        }

        if (Has(entry, FILE_ATTRIBUTE_SPARSE_FILE))
        {
            fileFlags |= ItemFlags.Sparse;
        }

        if (Has(entry, FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS) || Has(entry, FILE_ATTRIBUTE_RECALL_ON_OPEN) || Has(entry, FILE_ATTRIBUTE_OFFLINE))
        {
            fileFlags |= ItemFlags.CloudOnly;
        }
        else if ((fileFlags & (ItemFlags.Compressed | ItemFlags.Sparse)) != 0)
        {
            sizeOnDisk = compressedFileSize(Path.Join(folderPath, entry.Name)) ?? sizeOnDisk;
        }

        return new ItemRecord(id, parentId, entry.Name, sizeOnDisk, entry.LogicalSize, entry.LastModifiedUtc, fileFlags, entry.FileId);
    }

    private static bool Has(in DirectoryEntry entry, uint attribute) => (entry.Attributes & attribute) != 0;

    /// <summary>The real allocation of a compressed or sparse file, from <c>GetCompressedFileSizeW</c>; null on failure.</summary>
    private static long? CompressedFileSize(string path)
    {
        var low = GetCompressedFileSize(DirectoryLister.ToExtendedPath(path), out var high);
        if (low == INVALID_FILE_SIZE && Marshal.GetLastPInvokeError() != 0)
        {
            return null;
        }

        return (long)((ulong)high << 32 | low);
    }

    /// <summary>The Scan Root's last write time; if even that can't be read, listing it fails too and it is reported Unreadable.</summary>
    private static DateTime ScanRootLastModifiedUtc(string rootPath)
    {
        try
        {
            return Directory.GetLastWriteTimeUtc(rootPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private readonly record struct PendingFolder(
        string Path, ulong Id, ulong ParentId, string Name, DateTime LastModifiedUtc, ulong FileId);
}
