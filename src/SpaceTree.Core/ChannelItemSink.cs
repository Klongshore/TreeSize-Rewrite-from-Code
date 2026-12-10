using System.Collections.Concurrent;

namespace SpaceTree.Core;

/// <summary>
/// Queues records from any number of scanner threads until the UI thread takes them
/// (see <see cref="ViewModels.TreeViewModel.ApplyPendingRecords"/>).
/// </summary>
public sealed class ChannelItemSink : IItemSink
{
    private readonly ConcurrentQueue<ItemRecord> _records = new();

    public void Add(in ItemRecord record) => _records.Enqueue(record);

    /// <summary>Takes the oldest queued record, if there is one.</summary>
    public bool TryTake(out ItemRecord record) => _records.TryDequeue(out record);
}
