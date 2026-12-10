using SpaceTree.Core;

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
        pending.Push(new PendingFolder(rootPath, ScanRootId, 0, rootPath, Directory.GetLastWriteTimeUtc(rootPath), FileId: 0));
        var nextId = ScanRootId + 1;
        long itemsFound = 0;

        while (pending.TryPop(out var folder))
        {
            if (ct.IsCancellationRequested)
            {
                return new ScanOutcome(ScanKind.Walk, Completed: false, Journal: null);
            }

            entries.Clear();
            var readable = lister.List(folder.Path, entries) == 0;

            // A folder is reported once we know whether it could be read, so Unreadable is never a second record.
            sink.Add(new ItemRecord(
                folder.Id,
                folder.ParentId,
                folder.Name,
                0,
                0,
                folder.LastModifiedUtc,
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
                if (entry.IsFolder && !entry.IsReparsePoint)
                {
                    pending.Push(new PendingFolder(Path.Join(folder.Path, entry.Name), id, folder.Id, entry.Name, entry.LastModifiedUtc, entry.FileId));
                    continue;
                }

                // Folders behind reparse points (junctions, symbolic links, ...) are not entered; #9 refines this.
                sink.Add(entry.IsFolder
                    ? new ItemRecord(id, folder.Id, entry.Name, 0, 0, entry.LastModifiedUtc, ItemFlags.Folder, entry.FileId)
                    : new ItemRecord(id, folder.Id, entry.Name, entry.SizeOnDisk, entry.LogicalSize, entry.LastModifiedUtc, ItemFlags.None, entry.FileId));
                itemsFound++;
            }

            progress?.Report(new ScanProgress(itemsFound, folder.Path));
        }

        return new ScanOutcome(ScanKind.Walk, Completed: true, Journal: null);
    }

    private readonly record struct PendingFolder(
        string Path, ulong Id, ulong ParentId, string Name, DateTime LastModifiedUtc, ulong FileId);
}
