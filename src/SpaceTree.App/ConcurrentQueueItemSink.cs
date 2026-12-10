using System.Collections.Concurrent;
using SpaceTree.Core;

namespace SpaceTree.App;

/// <summary>Collects scanner records on any thread, to be drained on the UI thread when the Scan is done.</summary>
internal sealed class ConcurrentQueueItemSink : IItemSink
{
    public ConcurrentQueue<ItemRecord> Records { get; } = new();

    public void Add(in ItemRecord record) => Records.Enqueue(record);
}
