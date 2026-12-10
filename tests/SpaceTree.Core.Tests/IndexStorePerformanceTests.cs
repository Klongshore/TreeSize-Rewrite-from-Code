using System.Diagnostics;
using Moq;

namespace SpaceTree.Core.Tests;

[TestClass]
public sealed class IndexStorePerformanceTests
{
    private const int FolderCount = 1_000;
    private const int FilesPerFolder = 999;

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
            var tree = BuildSyntheticTree();
            store.Save(tree, new IndexHeader("NTFS-PERF", @"C:\", ScanKind.Fast, DateTime.UtcNow, new JournalPosition(1, 2), 0));

            var stopwatch = Stopwatch.StartNew();
            var loaded = store.TryLoad("NTFS-PERF", out _, out var header);
            stopwatch.Stop();
            TestContext.WriteLine($"Loaded {header?.ItemCount} Items in {stopwatch.Elapsed.TotalMilliseconds:F0} ms.");

            Assert.IsTrue(loaded);
            Assert.AreEqual(1 + FolderCount + (FolderCount * FilesPerFolder), header!.ItemCount);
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

    /// <summary>A Scan Root holding 1,000 folders of 999 files each: 1,000,001 Items.</summary>
    private static ItemTree BuildSyntheticTree()
    {
        var modified = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var builder = new ItemTreeBuilder();
        builder.Add(new ItemRecord(1, 0, @"C:\", 0, 0, modified, ItemFlags.Folder, 0));
        ulong nextId = 2;
        for (var f = 0; f < FolderCount; f++)
        {
            var folderId = nextId++;
            builder.Add(new ItemRecord(folderId, 1, $"folder{f:D4}", 0, 0, modified, ItemFlags.Folder, folderId));
            for (var i = 0; i < FilesPerFolder; i++)
            {
                var fileId = nextId++;
                long size = (long)(fileId * 4096 % 10_000_000);
                builder.Add(new ItemRecord(fileId, folderId, $"file{i:D4}.bin", size, size - 1, modified.AddSeconds(i), ItemFlags.None, fileId));
            }
        }

        return builder.Build();
    }
}
