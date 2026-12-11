using Moq;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class ScanQueueTests
{
    private sealed class Gate
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Started { get; private set; }

        public Task Run(CancellationToken _)
        {
            Started = true;
            return Release.Task;
        }
    }

    [TestMethod]
    public async Task given_two_scans_when_queued_then_the_second_starts_only_after_the_first_ends()
    {
        var queue = new ScanQueue();
        var first = new Gate();
        var second = new Gate();

        var a = queue.EnqueueAsync("a", first.Run, CancellationToken.None);
        var b = queue.EnqueueAsync("b", second.Run, CancellationToken.None);
        await Task.Delay(50);

        Assert.IsTrue(first.Started);
        Assert.IsFalse(second.Started);
        first.Release.SetResult();
        await a;
        second.Release.SetResult();
        await b;
        Assert.IsTrue(second.Started);
    }

    [TestMethod]
    public async Task given_three_scans_when_queued_then_they_start_in_order()
    {
        var queue = new ScanQueue();
        var order = new List<string>();
        var gates = new[] { new Gate(), new Gate(), new Gate() };
        var tasks = new List<Task>();
        for (var i = 0; i < 3; i++)
        {
            var name = "scan" + i;
            var gate = gates[i];
            tasks.Add(queue.EnqueueAsync(name, async ct => { order.Add(name); await gate.Run(ct); }, CancellationToken.None));
        }

        foreach (var gate in gates)
        {
            gate.Release.SetResult();
        }

        await Task.WhenAll(tasks);
        CollectionAssert.AreEqual(new[] { "scan0", "scan1", "scan2" }, order);
    }

    [TestMethod]
    public async Task given_queued_scans_when_asked_then_positions_are_running_next_and_not_queued()
    {
        var queue = new ScanQueue();
        var first = new Gate();
        var second = new Gate();
        var a = queue.EnqueueAsync("a", first.Run, CancellationToken.None);
        var b = queue.EnqueueAsync("b", second.Run, CancellationToken.None);

        Assert.AreEqual(0, queue.PositionOf("a"));
        Assert.AreEqual(1, queue.PositionOf("b"));
        Assert.AreEqual(-1, queue.PositionOf("c"));
        Assert.AreEqual("a", queue.RunningOwner);

        first.Release.SetResult();
        await a;
        Assert.AreEqual(0, queue.PositionOf("b"));
        Assert.AreEqual(-1, queue.PositionOf("a"));
        second.Release.SetResult();
        await b;
        Assert.IsNull(queue.RunningOwner);
    }

    [TestMethod]
    public async Task given_a_waiting_scan_when_cancelled_then_it_throws_never_runs_and_leaves_the_queue()
    {
        var queue = new ScanQueue();
        var first = new Gate();
        var second = new Gate();
        using var cts = new CancellationTokenSource();
        var third = new Gate();
        var a = queue.EnqueueAsync("a", first.Run, CancellationToken.None);
        var b = queue.EnqueueAsync("b", second.Run, cts.Token);
        var c = queue.EnqueueAsync("c", third.Run, CancellationToken.None);

        await cts.CancelAsync();

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => b);
        Assert.AreEqual(-1, queue.PositionOf("b"));
        Assert.AreEqual(1, queue.PositionOf("c"));
        first.Release.SetResult();
        await a;
        third.Release.SetResult();
        await c;
        Assert.IsFalse(second.Started);
        Assert.IsTrue(third.Started);
    }

    [TestMethod]
    public async Task given_a_failing_scan_when_it_ends_then_its_caller_gets_the_exception_and_the_next_scan_runs()
    {
        var queue = new ScanQueue();
        var next = new Gate();
        var a = queue.EnqueueAsync("a", _ => Task.FromException(new InvalidOperationException("boom")), CancellationToken.None);
        var b = queue.EnqueueAsync("b", next.Run, CancellationToken.None);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => a);
        next.Release.SetResult();
        await b;
        Assert.IsTrue(next.Started);
    }

    [TestMethod]
    public async Task given_the_queue_when_it_changes_then_changed_is_raised()
    {
        var queue = new ScanQueue();
        var raised = 0;
        queue.Changed += (_, _) => Interlocked.Increment(ref raised);
        var gate = new Gate();

        var a = queue.EnqueueAsync("a", gate.Run, CancellationToken.None);
        Assert.AreEqual(1, raised);
        gate.Release.SetResult();
        await a;

        Assert.AreEqual(2, raised);
    }

    [TestMethod]
    public async Task given_a_waiting_queued_scanner_when_cancelled_then_it_reports_a_cancelled_scan_without_running()
    {
        var queue = new ScanQueue();
        var first = new Gate();
        var a = queue.EnqueueAsync("a", first.Run, CancellationToken.None);
        var inner = new Mock<IScanner>();
        using var cts = new CancellationTokenSource();
        var scanner = new QueuedScanner(queue, "b", inner.Object);
        var root = new ScanRoot(@"C:\", new VolumeInfo(@"C:\", "", "NTFS", VolumeKind.Fixed, 0, 0, "C"));

        var scan = scanner.ScanAsync(root, new Mock<IItemSink>().Object, null, cts.Token);
        await cts.CancelAsync();
        var outcome = await scan;

        Assert.IsFalse(outcome.Completed);
        inner.Verify(s => s.ScanAsync(It.IsAny<ScanRoot>(), It.IsAny<IItemSink>(), It.IsAny<IProgress<ScanProgress>?>(), It.IsAny<CancellationToken>()), Times.Never);
        first.Release.SetResult();
        await a;
    }
}
