using System.Diagnostics;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class FilterPerformanceTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(500);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [TestCategory("Performance")]
    public void given_tree_of_one_million_items_when_filtered_and_cleared_then_each_takes_at_most_500_ms()
    {
        var view = new TreeViewModel(SyntheticTree.Build());

        var stopwatch = Stopwatch.StartNew();
        view.SetFilter("*.bin");
        var filtering = stopwatch.Elapsed;
        stopwatch.Restart();
        view.SetFilter(null);
        var clearing = stopwatch.Elapsed;
        TestContext.WriteLine($"SetFilter(\"*.bin\"): {filtering.TotalMilliseconds:F0} ms; SetFilter(null): {clearing.TotalMilliseconds:F0} ms.");

        Assert.IsLessThanOrEqualTo(Limit, filtering, $"Filtering took {filtering}.");
        Assert.IsLessThanOrEqualTo(Limit, clearing, $"Clearing took {clearing}.");
    }
}
