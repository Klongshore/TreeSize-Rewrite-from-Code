namespace SpaceTree.Core;

/// <summary>
/// A scanner whose Scans go through a <see cref="ScanQueue"/>. A Scan cancelled while it waits ends as a cancelled Scan
/// (<see cref="ScanOutcome.Completed"/> false) without ever running.
/// </summary>
public sealed class QueuedScanner(ScanQueue queue, object owner, IScanner inner) : IScanner
{
    public async Task<ScanOutcome> ScanAsync(ScanRoot root, IItemSink sink, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        ScanOutcome? outcome = null;
        try
        {
            await queue.EnqueueAsync(owner, async token => outcome = await inner.ScanAsync(root, sink, progress, token).ConfigureAwait(false), ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (outcome is null && ct.IsCancellationRequested)
        {
            // Cancelled while waiting its turn.
            return new ScanOutcome(ScanKind.Walk, Completed: false, Journal: null);
        }

        return outcome ?? throw new InvalidOperationException("The queued Scan ended without running.");
    }
}
