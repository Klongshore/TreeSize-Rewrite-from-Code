namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class SingleScanTests
{
    [TestMethod]
    public void given_a_running_scan_when_a_new_scan_starts_then_the_running_one_is_cancelled()
    {
        var scans = new SingleScan();
        var first = scans.Start();

        var second = scans.Start();

        Assert.IsTrue(first.IsCancellationRequested);
        Assert.IsFalse(second.IsCancellationRequested);
    }

    [TestMethod]
    public void given_a_running_scan_when_cancelled_then_its_token_is_cancelled()
    {
        var scans = new SingleScan();
        var token = scans.Start();

        scans.Cancel();

        Assert.IsTrue(token.IsCancellationRequested);
    }

    [TestMethod]
    public void given_no_scan_when_cancelled_then_nothing_happens()
    {
        var scans = new SingleScan();

        scans.Cancel();

        Assert.IsFalse(scans.Start().IsCancellationRequested);
    }
}
