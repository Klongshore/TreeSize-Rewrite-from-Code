using System.Diagnostics;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class LargestFilesPerformanceTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(500);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [TestCategory("Performance")]
    public void given_tree_of_one_million_items_when_recomputed_with_count_1000_then_it_takes_at_most_500_ms()
    {
        var vm = new LargestFilesViewModel(new TreeViewModel(SyntheticTree.Build()), TimeProvider.System, 1000, _ => { });

        var stopwatch = Stopwatch.StartNew();
        vm.Recompute();
        var elapsed = stopwatch.Elapsed;
        TestContext.WriteLine($"Recompute(): {elapsed.TotalMilliseconds:F0} ms.");

        Assert.AreEqual(1000, vm.Rows.Count);
        Assert.IsLessThanOrEqualTo(Limit, elapsed, $"Recompute took {elapsed}.");
    }
}
