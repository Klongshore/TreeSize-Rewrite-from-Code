namespace SpaceTree.Core.Ntfs;

/// <summary>
/// The platform-free part of a Fast Scan: reads the whole MFT of an NTFS Volume and emits the Items below the Scan
/// Root, the same tree a Walk Scan of it gives. The Windows scanner supplies the raw Volume and the journal position.
/// </summary>
public static class MftScan
{
    /// <param name="volume">The Scan Root's Volume, opened for raw reads.</param>
    /// <param name="journal">The change-journal position queried before the MFT is read; null when there is no journal.</param>
    /// <param name="root">The Scan Root: the Volume root or a folder on it.</param>
    /// <param name="sink">Receives the Items, all at once after the whole MFT is read.</param>
    /// <exception cref="DirectoryNotFoundException">The Scan Root is not a folder on the Volume.</exception>
    /// <exception cref="InvalidDataException">The MFT can't be located.</exception>
    public static ScanOutcome Run(INtfsVolume volume, JournalPosition? journal, ScanRoot root, IItemSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(sink);

        // Windows paths, handled as text so this runs (and is tested) on any OS.
        var rootPath = root.Path.TrimEnd('\\');
        var volumeRootPath = root.Volume.RootPath.TrimEnd('\\');
        if (!rootPath.StartsWith(volumeRootPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new DirectoryNotFoundException($"{root.Path} is not on {root.Volume.RootPath}.");
        }

        var relativePath = rootPath[volumeRootPath.Length..];
        var records = MftReader.ReadAll(volume, ct);
        if (records is null || ct.IsCancellationRequested)
        {
            return new ScanOutcome(ScanKind.Fast, Completed: false, journal);
        }

        var emitter = new MftItemEmitter(records);
        var scanRootRecord = emitter.ResolveFolder(relativePath.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            ?? throw new DirectoryNotFoundException($"{root.Path} is not a folder on {root.Volume.RootPath}.");
        emitter.Emit(scanRootRecord, relativePath.Length == 0 ? root.Volume.RootPath : rootPath, sink, ct);
        return new ScanOutcome(ScanKind.Fast, Completed: !ct.IsCancellationRequested, journal);
    }
}
