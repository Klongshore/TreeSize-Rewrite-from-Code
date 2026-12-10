using SpaceTree.Core;
using SpaceTree.Core.Ntfs;

namespace SpaceTree.Scanners;

/// <summary>
/// A Fast Scan: reads the NTFS Master File Table directly. Needs administrator rights and an NTFS Volume with a drive
/// letter. Every Item arrives at once, after the whole MFT is read (there is no live filling). Falls back to a Walk Scan
/// (the outcome then says <see cref="ScanKind.Walk"/>) when the Volume can't be read raw or the Scan Root lies through a Link.
/// </summary>
public sealed class FastScanner : IScanner
{
    public Task<ScanOutcome> ScanAsync(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(sink);
        return Task.Run(() => Scan(root, sink, progress, ct), CancellationToken.None);
    }

    private static async Task<ScanOutcome> Scan(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        ScanOutcome? outcome;
        try
        {
            outcome = ScanMft(root, sink, progress, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            // Nothing reached the sink yet (Items are emitted only after the whole MFT is read), so a Walk Scan can take over:
            // the raw Volume can't be opened, the MFT can't be located, or the Scan Root lies through a Link.
            outcome = null;
        }

        return outcome ?? await new WalkScanner().ScanAsync(root, sink, progress, ct);
    }

    private static ScanOutcome ScanMft(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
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
