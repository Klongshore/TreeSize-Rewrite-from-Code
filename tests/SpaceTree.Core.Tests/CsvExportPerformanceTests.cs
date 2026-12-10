using System.Diagnostics;
using System.Text;
using SpaceTree.Core.Export;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class CsvExportPerformanceTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [TestCategory("Performance")]
    public async Task given_tree_of_one_million_items_when_snapshot_and_written_then_it_takes_at_most_20_s()
    {
        var tree = SyntheticTree.Build();
        var path = Path.Combine(Path.GetTempPath(), $"spacetree-export-{Guid.NewGuid():N}.csv");
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var snapshot = TreeExportSnapshot.Create(tree.Root, foldersOnly: false);
            await using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            {
                await CsvExport.WriteTreeAsync(snapshot, writer, null, CancellationToken.None);
            }

            var elapsed = stopwatch.Elapsed;
            TestContext.WriteLine($"Snapshot and write: {elapsed.TotalMilliseconds:F0} ms.");

            Assert.HasCount(1_000_001, snapshot.Rows);
            Assert.IsLessThanOrEqualTo(Limit, elapsed, $"Export took {elapsed}.");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
