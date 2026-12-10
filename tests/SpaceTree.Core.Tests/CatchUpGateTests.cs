using Moq;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

/// <summary>When a Catch-up may start (focus throttle) and what Refresh does where a Catch-up is available.</summary>
[TestClass]
public sealed class CatchUpGateTests
{
    private static readonly DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private long _ticks;

    private CatchUpGate CreateGate()
    {
        _ticks = 1_000;
        var clock = new Mock<TimeProvider>();
        clock.Setup(c => c.TimestampFrequency).Returns(1000);   // one tick per millisecond
        clock.Setup(c => c.GetTimestamp()).Returns(() => _ticks);
        return new CatchUpGate(clock.Object);
    }

    [TestMethod]
    public void given_no_catch_up_before_when_focus_regained_then_it_may_start()
    {
        Assert.IsTrue(CreateGate().TryBegin(throttled: true));
    }

    [TestMethod]
    public void given_a_catch_up_running_when_another_is_asked_for_then_it_may_not_start_even_unthrottled()
    {
        var gate = CreateGate();
        gate.TryBegin(throttled: false);

        Assert.IsFalse(gate.TryBegin(throttled: true));
        Assert.IsFalse(gate.TryBegin(throttled: false));
    }

    [TestMethod]
    public void given_a_catch_up_that_ended_less_than_5_seconds_after_it_started_when_focus_regained_then_it_may_not_start()
    {
        var gate = CreateGate();
        gate.TryBegin(throttled: true);
        _ticks += 1000;
        gate.End();
        _ticks += 3999;

        Assert.IsFalse(gate.TryBegin(throttled: true));
    }

    [TestMethod]
    public void given_5_seconds_since_the_last_start_when_focus_regained_then_it_may_start_again()
    {
        var gate = CreateGate();
        gate.TryBegin(throttled: true);
        gate.End();
        _ticks += 5000;

        Assert.IsTrue(gate.TryBegin(throttled: true));
    }

    [TestMethod]
    public void given_a_catch_up_just_ended_when_refresh_is_asked_for_then_it_is_not_throttled()
    {
        var gate = CreateGate();
        gate.TryBegin(throttled: true);
        gate.End();

        Assert.IsTrue(gate.TryBegin(throttled: false));
    }

    [TestMethod]
    public async Task given_a_catch_up_available_when_refresh_is_chosen_then_the_whole_volume_is_caught_up_and_no_folder_is_scanned()
    {
        var folderScans = 0;
        var tree = new ItemTreeBuilder();
        tree.Add(new ItemRecord(1, 0, @"C:\", 0, 0, Modified, ItemFlags.Folder, 5));
        tree.Add(new ItemRecord(2, 1, "a.txt", 10, 10, Modified, ItemFlags.None, 20));
        var view = new TreeViewModel(tree.Build())
        {
            RefreshScanFor = path =>
            {
                folderScans++;
                return (Mock.Of<IScanner>(), new ScanRoot(path, null!));
            },
        };
        var caughtUp = 0;
        var menu = new ContextMenuViewModel(view, Mock.Of<IClipboard>(), recycle: null, refreshVolume: () =>
        {
            caughtUp++;
            return Task.CompletedTask;
        })
        {
            Target = view.Rows[0],
        };

        await menu.RefreshCommand.ExecuteAsync(null);

        Assert.AreEqual(1, caughtUp);
        Assert.AreEqual(0, folderScans);
    }
}
