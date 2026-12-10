using System.Diagnostics;
using SpaceTree.Core.Treemap;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class TreemapPerformanceTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(200);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [TestCategory("Performance")]
    public void given_tree_of_one_million_items_when_laid_out_then_it_takes_at_most_200_ms()
    {
        var root = SyntheticTree.Build().Root;
        TreemapLayout.Compute(root, new TreemapRect(0, 0, 1600, 1000)); // warm up the JIT

        var stopwatch = Stopwatch.StartNew();
        var result = TreemapLayout.Compute(root, new TreemapRect(0, 0, 1600, 1000));
        var elapsed = stopwatch.Elapsed;
        TestContext.WriteLine($"Compute(): {elapsed.TotalMilliseconds:F0} ms, {result.Boxes.Count} boxes.");

        Assert.IsGreaterThan(0, result.Boxes.Count);
        Assert.IsLessThanOrEqualTo(Limit, elapsed, $"Compute took {elapsed}.");
    }
}
