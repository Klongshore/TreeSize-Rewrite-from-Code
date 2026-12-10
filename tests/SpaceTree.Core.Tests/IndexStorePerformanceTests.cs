using System.Diagnostics;
using Moq;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class IndexStorePerformanceTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [TestCategory("Performance")]
    public void given_saved_index_of_one_million_items_when_loaded_then_takes_at_most_two_seconds()
    {
        var folder = Path.Combine(Path.GetTempPath(), "SpaceTreeIndexPerf", Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new Mock<TimeProvider>();
            clock.Setup(c => c.GetUtcNow()).Returns(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
            var store = new IndexStore(folder, clock.Object);
            var tree = SyntheticTree.Build();
            store.Save(tree, new IndexHeader("NTFS-PERF", @"C:\", ScanKind.Fast, DateTime.UtcNow, new JournalPosition(1, 2), 0));

            var stopwatch = Stopwatch.StartNew();
            var loaded = store.TryLoad("NTFS-PERF", out _, out var header);
            stopwatch.Stop();
            TestContext.WriteLine($"Loaded {header?.ItemCount} Items in {stopwatch.Elapsed.TotalMilliseconds:F0} ms.");

            Assert.IsTrue(loaded);
            Assert.AreEqual(1 + SyntheticTree.FolderCount + (SyntheticTree.FolderCount * SyntheticTree.FilesPerFolder), header!.ItemCount);
            Assert.IsLessThanOrEqualTo(TimeSpan.FromSeconds(2), stopwatch.Elapsed, $"Loading took {stopwatch.Elapsed}.");
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
