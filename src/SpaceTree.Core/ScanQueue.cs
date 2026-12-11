namespace SpaceTree.Core;

/// <summary>
/// Runs Scans one at a time across all tabs, in the order they were queued. A Scan that is waiting can be cancelled and then
/// never runs. Safe to call from any thread.
/// </summary>
public sealed class ScanQueue
{
    private readonly Lock _lock = new();

    /// <summary>The Scans queued, the running one first.</summary>
    private readonly List<Entry> _entries = [];

    /// <summary>Raised whenever the queue changes: a Scan is queued, starts or leaves. May be raised on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>The owner of the running Scan; null when nothing runs.</summary>
    public object? RunningOwner
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count > 0 ? _entries[0].Owner : null;
            }
        }
    }

    /// <summary>
    /// Queues <paramref name="scan"/> and runs it when every Scan queued before it has ended. Completes when it has run.
    /// </summary>
    /// <param name="owner">What the Scan is for (a tab): <see cref="PositionOf"/> finds it again.</param>
    /// <param name="ct">Cancels the Scan while it waits (it then never runs) and is passed to it once it runs.</param>
    /// <exception cref="OperationCanceledException">Cancelled while waiting.</exception>
    /// <exception cref="Exception">Whatever <paramref name="scan"/> throws; the next Scan still runs.</exception>
    public async Task EnqueueAsync(object owner, Func<CancellationToken, Task> scan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(scan);
        ct.ThrowIfCancellationRequested();
        var entry = new Entry(owner);
        lock (_lock)
        {
            _entries.Add(entry);
            if (_entries.Count == 1)
            {
                entry.Turn.SetResult();
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            await entry.Turn.Task.WaitAsync(ct).ConfigureAwait(false);
            await scan(ct).ConfigureAwait(false);
        }
        finally
        {
            Leave(entry);
        }
    }

    /// <returns>0 when <paramref name="owner"/>'s Scan runs, 1 when it is next, and so on; -1 when it isn't queued.</returns>
    public int PositionOf(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        lock (_lock)
        {
            return _entries.FindIndex(e => ReferenceEquals(e.Owner, owner));
        }
    }

    private void Leave(Entry entry)
    {
        lock (_lock)
        {
            var index = _entries.IndexOf(entry);
            if (index < 0)
            {
                return;
            }

            _entries.RemoveAt(index);
            if (index == 0 && _entries.Count > 0)
            {
                _entries[0].Turn.TrySetResult();
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Entry(object owner)
    {
        public object Owner { get; } = owner;

        public TaskCompletionSource Turn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
