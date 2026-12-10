using Microsoft.Extensions.Time.Testing;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class TreeChangeThrottleTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    [TestMethod]
    public void given_no_earlier_run_when_requested_then_runs_at_once()
    {
        var time = new FakeTimeProvider();
        var runs = 0;
        var throttle = new TreeChangeThrottle(time, Interval, () => runs++);

        throttle.Request();

        Assert.AreEqual(1, runs);
    }

    [TestMethod]
    public void given_a_run_just_happened_when_requested_then_waits_for_the_interval()
    {
        var time = new FakeTimeProvider();
        var runs = 0;
        var throttle = new TreeChangeThrottle(time, Interval, () => runs++);
        throttle.Request();

        throttle.Request();
        time.Advance(TimeSpan.FromMilliseconds(999));
        Assert.AreEqual(1, runs);
        time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.AreEqual(2, runs);
    }

    [TestMethod]
    public void given_rapid_requests_when_interval_ends_then_they_merge_into_one_run()
    {
        var time = new FakeTimeProvider();
        var runs = 0;
        var throttle = new TreeChangeThrottle(time, Interval, () => runs++);
        throttle.Request();

        for (var i = 0; i < 10; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(50));
            throttle.Request();
        }

        time.Advance(Interval);

        Assert.AreEqual(2, runs);
    }

    [TestMethod]
    public void given_interval_passed_since_the_last_run_when_requested_then_runs_at_once_again()
    {
        var time = new FakeTimeProvider();
        var runs = 0;
        var throttle = new TreeChangeThrottle(time, Interval, () => runs++);
        throttle.Request();
        time.Advance(Interval);

        throttle.Request();

        Assert.AreEqual(2, runs);
    }

    [TestMethod]
    public void given_a_scheduled_run_when_it_has_run_then_a_new_request_waits_a_full_interval_from_it()
    {
        var time = new FakeTimeProvider();
        var runs = 0;
        var throttle = new TreeChangeThrottle(time, Interval, () => runs++);
        throttle.Request();
        throttle.Request();
        time.Advance(Interval);

        throttle.Request();
        Assert.AreEqual(2, runs);
        time.Advance(Interval);

        Assert.AreEqual(3, runs);
    }

    [TestMethod]
    public void given_a_scheduled_run_when_disposed_then_it_never_runs()
    {
        var time = new FakeTimeProvider();
        var runs = 0;
        var throttle = new TreeChangeThrottle(time, Interval, () => runs++);
        throttle.Request();
        throttle.Request();

        throttle.Dispose();
        time.Advance(Interval);

        Assert.AreEqual(1, runs);
    }
}
