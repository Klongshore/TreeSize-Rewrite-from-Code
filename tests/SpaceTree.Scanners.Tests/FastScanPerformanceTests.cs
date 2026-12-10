using System.Diagnostics;
using SpaceTree.Core;

namespace SpaceTree.Scanners.Tests;

/// <summary>
/// Fast Scan speed on the test NTFS Volume (the CI <c>performance</c> job). The 1,000,000 files are created once per
/// Volume: a marker file next to the folder records that they are complete.
/// </summary>
[TestClass]
[TestCategory("Performance")]
[DoNotParallelize]
public sealed class FastScanPerformanceTests
{
    private const int FolderCount = 1_000;
    private const int FilesPerFolder = 1_000;
    private const string PerfFolder = "perf";
    private const string CompleteMarker = "perf-complete.txt";

    private static string _volumeRoot = "";

    public TestContext TestContext { get; set; } = null!;

    [ClassInitialize]
    public static void CreateFiles(TestContext context)
    {
        _volumeRoot = NtfsFixture.VolumeRoot();
        var marker = Path.Combine(_volumeRoot, CompleteMarker);
        if (File.Exists(marker))
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var perf = Path.Combine(_volumeRoot, PerfFolder);
        Parallel.For(0, FolderCount, folder =>
        {
            var folderPath = Path.Combine(perf, $"folder{folder:D4}");
            Directory.CreateDirectory(folderPath);
            for (var file = 0; file < FilesPerFolder; file++)
            {
                // OpenOrCreate, so a run interrupted half-way can finish the job.
                File.OpenHandle(Path.Combine(folderPath, $"file{file:D4}.txt"), FileMode.OpenOrCreate, FileAccess.Write).Dispose();
            }
        });
        File.WriteAllText(marker, "");
        context.WriteLine($"Created {FolderCount * FilesPerFolder:N0} files in {stopwatch.Elapsed.TotalSeconds:F0} s.");
    }

    [TestMethod]
    public async Task given_one_million_files_when_the_volume_is_fast_scanned_then_it_takes_at_most_ten_seconds()
    {
        var sink = new CountingSink();
        var root = new ScanRoot(_volumeRoot, new VolumeInfo(_volumeRoot, NtfsFixture.VolumeLabel, "NTFS", VolumeKind.Fixed, 0, 0, ""));

        var stopwatch = Stopwatch.StartNew();
        var outcome = await new FastScanner().ScanAsync(root, sink, progress: null, CancellationToken.None);
        stopwatch.Stop();
        TestContext.WriteLine($"Fast Scan found {sink.Count:N0} Items in {stopwatch.Elapsed.TotalMilliseconds:F0} ms.");

        Assert.IsTrue(outcome.Completed);
        Assert.IsGreaterThanOrEqualTo((long)FolderCount * FilesPerFolder, sink.Count);
        Assert.IsLessThanOrEqualTo(TimeSpan.FromSeconds(10), stopwatch.Elapsed, $"The Fast Scan took {stopwatch.Elapsed}.");
    }

    private sealed class CountingSink : IItemSink
    {
        private long _count;

        public long Count => Interlocked.Read(ref _count);

        public void Add(in ItemRecord record) => Interlocked.Increment(ref _count);
    }
}
