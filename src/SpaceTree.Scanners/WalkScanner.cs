using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SpaceTree.Core;
using static SpaceTree.Scanners.NativeMethods;

namespace SpaceTree.Scanners;

/// <summary>
/// A Walk Scan: lists the Scan Root folder by folder. Works on any Volume without admin rights.
/// Several workers list folders at once, pulling them from a shared queue; a folder is reported
/// before anything inside it.
/// </summary>
public sealed class WalkScanner : IScanner
{
    private const ulong ScanRootId = 1;
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    private readonly int _workerCount;

    public WalkScanner()
        : this(Math.Clamp(Environment.ProcessorCount, 2, 16))
    {
    }

    /// <summary>A Walk Scan with a set number of workers; 1 gives a single-threaded walk.</summary>
    internal WalkScanner(int workerCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workerCount, 1);
        _workerCount = workerCount;
    }

    public Task<ScanOutcome> ScanAsync(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(sink);
        // Even resolving the Scan Root can block (a sleeping disk, an unreachable share), so none of it runs on the caller's thread.
        return Task.Run(() => new Walk(root, sink, progress, _workerCount).RunAsync(ct), CancellationToken.None);
    }

    /// <summary>The state one Scan's workers share.</summary>
    private sealed class Walk(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, int workerCount)
    {
        private readonly ConcurrentQueue<PendingFolder> _queue = new();

        /// <summary>One count per queued folder, plus one per worker once the Scan is complete.</summary>
        private readonly SemaphoreSlim _queued = new(0);

        /// <summary>Folders queued but not yet listed; the Scan is complete when it reaches 0.</summary>
        private int _pending;

        private ulong _lastId = ScanRootId;
        private long _itemsFound;
        private long _lastProgressTimestamp;

        public async Task<ScanOutcome> RunAsync(CancellationToken ct)
        {
            var rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root.Path));
            Enqueue(new PendingFolder(rootPath, ScanRootId, 0, rootPath, ScanRootLastModifiedUtc(rootPath), FileId: 0));

            // If a worker fails, the others stop too, and the failure surfaces from WhenAll.
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var workers = new Task[workerCount];
            for (var i = 0; i < workerCount; i++)
            {
                workers[i] = Task.Run(() => RunWorkerAsync(rootPath, stop), CancellationToken.None);
            }

            try
            {
                await Task.WhenAll(workers).ConfigureAwait(false);
            }
            finally
            {
                _queued.Dispose();
            }

            var completed = Volatile.Read(ref _pending) == 0;
            progress?.Report(new ScanProgress(Interlocked.Read(ref _itemsFound), null));
            return new ScanOutcome(ScanKind.Walk, completed, Journal: null);
        }

        private async Task RunWorkerAsync(string rootPath, CancellationTokenSource stop)
        {
            var lister = new DirectoryLister(rootPath);
            var entries = new List<DirectoryEntry>();
            try
            {
                while (true)
                {
                    await _queued.WaitAsync(stop.Token).ConfigureAwait(false);

                    // Every count but the completion ones matches a queued folder, so an empty queue means the Scan is done.
                    if (!_queue.TryDequeue(out var folder))
                    {
                        return;
                    }

                    List(folder, lister, entries);
                    if (Interlocked.Decrement(ref _pending) == 0)
                    {
                        _queued.Release(workerCount);
                        return;
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // Cancelled between folders: stop listing; the Scan ends incomplete.
            }
            catch
            {
                await stop.CancelAsync().ConfigureAwait(false);
                throw;
            }
        }

        private void List(PendingFolder folder, DirectoryLister lister, List<DirectoryEntry> entries)
        {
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
            var found = 1;
            if (readable)
            {
                foreach (var entry in entries)
                {
                    var id = Interlocked.Increment(ref _lastId);
                    if (entry.IsFolder && !entry.IsLink)
                    {
                        // Reported by whichever worker lists it, after this folder's own record.
                        Enqueue(new PendingFolder(Path.Join(folder.Path, entry.Name), id, folder.Id, entry.Name, entry.LastModifiedUtc, entry.FileId));
                        continue;
                    }

                    // Junctions and symbolic links become Link Items and are never entered.
                    sink.Add(ToRecord(entry, id, folder.Id, folder.Path, CompressedFileSize));
                    found++;
                }
            }

            Interlocked.Add(ref _itemsFound, found);
            ReportProgress(folder.Path);
        }

        private void Enqueue(PendingFolder folder)
        {
            Interlocked.Increment(ref _pending);
            _queue.Enqueue(folder);
            _queued.Release();
        }

        /// <summary>Reports at most once per <see cref="ProgressInterval"/>, from whichever worker gets there first.</summary>
        private void ReportProgress(string currentPath)
        {
            if (progress is null)
            {
                return;
            }

            var last = Interlocked.Read(ref _lastProgressTimestamp);
            var now = Stopwatch.GetTimestamp();
            if (last != 0 && Stopwatch.GetElapsedTime(last, now) < ProgressInterval)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _lastProgressTimestamp, now, last) == last)
            {
                // Read after winning the interval, so a later report never shows a smaller count than an earlier one.
                progress.Report(new ScanProgress(Interlocked.Read(ref _itemsFound), currentPath));
            }
        }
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
