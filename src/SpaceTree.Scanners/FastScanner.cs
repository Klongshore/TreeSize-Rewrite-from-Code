using SpaceTree.Core;
using SpaceTree.Core.Ntfs;

namespace SpaceTree.Scanners;

/// <summary>
/// A Fast Scan: reads the NTFS Master File Table directly. Needs administrator rights and an NTFS Volume with a drive
/// letter. Every Item arrives at once, after the whole MFT is read (there is no live filling).
/// </summary>
public sealed class FastScanner : IScanner
{
    public Task<ScanOutcome> ScanAsync(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(sink);
        return Task.Run(() => Scan(root, sink, progress, ct), CancellationToken.None);
    }

    private static ScanOutcome Scan(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        using var volume = NtfsVolumeReader.Open(root.Volume.RootPath);

        // Queried before the MFT is read, so changes made during the Scan are replayed by the next Catch-up.
        var journal = volume.QueryJournal();
        var counting = new CountingSink(sink);
        var outcome = MftScan.Run(volume, journal, root with { Path = Path.GetFullPath(root.Path) }, counting, ct);
        progress?.Report(new ScanProgress(counting.Count, CurrentPath: null));
        return outcome;
    }

    /// <summary>Counts Items for the progress report; <see cref="MftScan"/> emits from one thread.</summary>
    private sealed class CountingSink(IItemSink inner) : IItemSink
    {
        public long Count { get; private set; }

        public void Add(in ItemRecord record)
        {
            inner.Add(record);
            Count++;
        }
    }
}
