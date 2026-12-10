using System.Diagnostics;
using SpaceTree.Core;
using SpaceTree.Core.ViewModels;

namespace SpaceTree.Scanners.Tests;

/// <summary>Catch-up speed on the test NTFS Volume (the CI <c>performance</c> job).</summary>
[TestClass]
[TestCategory("Performance")]
[DoNotParallelize]
public sealed class CatchUpPerformanceTests
{
    private const int FolderCount = 100;
    private const int FilesPerFolder = 100;
    private const int Changes = 1_000;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task given_a_thousand_file_changes_when_caught_up_then_it_takes_at_most_one_second()
    {
        var volumeRoot = NtfsFixture.VolumeRoot();
        var scanRootPath = Path.Combine(volumeRoot, "perf-catchup");
        if (Directory.Exists(scanRootPath))
        {
            Directory.Delete(scanRootPath, recursive: true);
        }

        for (var folder = 0; folder < FolderCount; folder++)
        {
            var folderPath = Path.Combine(scanRootPath, $"folder{folder:D3}");
            Directory.CreateDirectory(folderPath);
            for (var file = 0; file < FilesPerFolder; file++)
            {
                File.WriteAllBytes(Path.Combine(folderPath, $"file{file:D3}.txt"), new byte[100]);
            }
        }

        Run("fsutil.exe", $"usn createjournal m=33554432 a=4194304 {volumeRoot.TrimEnd('\\')}");
        var indexFolder = Path.Combine(Path.GetTempPath(), "SpaceTreeCatchUpPerf", Guid.NewGuid().ToString("N"));
        try
        {
            var provider = new WindowsVolumeProvider();
            var volume = provider.GetVolumeFor(scanRootPath);
            var scanRoot = new ScanRoot(scanRootPath, volume);
            var store = new IndexStore(indexFolder, TimeProvider.System);
            var catchUp = new CatchUpCoordinator(
                store, NtfsChangeJournal.TryOpen, new LaunchCoordinator(store, provider, _ => new FastScanner(), TimeProvider.System), isAdministrator: true);

            var builder = new ItemTreeBuilder();
            var outcome = await new FastScanner().ScanAsync(scanRoot, new BuilderSink(builder), progress: null, CancellationToken.None);
            var tree = builder.Build();
            store.Save(tree, new IndexHeader(volume.IndexKey, scanRoot.Path, ScanKind.Fast, DateTime.UtcNow, outcome.Journal, 0));
            var view = new TreeViewModel(tree);

            // 1,000 changes: 400 files grown, 300 deleted, 300 created.
            for (var i = 0; i < Changes; i++)
            {
                var folderPath = Path.Combine(scanRootPath, $"folder{i / FilesPerFolder % FolderCount:D3}");
                var path = Path.Combine(folderPath, $"file{i % FilesPerFolder:D3}.txt");
                if (i < 400)
                {
                    File.AppendAllText(path, "more");
                }
                else if (i < 700)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllBytes(Path.Combine(folderPath, $"new{i:D4}.txt"), new byte[50]);
                }
            }

            var stopwatch = Stopwatch.StartNew();
            var result = await catchUp.RunAsync(view, scanRoot, CancellationToken.None);
            stopwatch.Stop();
            TestContext.WriteLine($"Catch-up of {Changes:N0} changes took {stopwatch.Elapsed.TotalMilliseconds:F0} ms.");

            Assert.AreEqual(CatchUpOutcome.CaughtUp, result, "The Catch-up fell back to a full Fast Scan.");
            Assert.IsLessThanOrEqualTo(TimeSpan.FromSeconds(1), stopwatch.Elapsed, $"The Catch-up took {stopwatch.Elapsed}.");
            Assert.AreEqual(FolderCount * FilesPerFolder - 300 + 300 + FolderCount + 1, CountItems(tree.Root));
        }
        finally
        {
            if (Directory.Exists(indexFolder))
            {
                Directory.Delete(indexFolder, recursive: true);
            }
        }
    }

    private static long CountItems(Item item) => 1 + (item.Children?.Sum(CountItems) ?? 0);

    private static void Run(string fileName, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{fileName} {arguments} exited with {process.ExitCode}: {output.Result}{error}");
        }
    }

    private sealed class BuilderSink(ItemTreeBuilder builder) : IItemSink
    {
        private readonly Lock _lock = new();

        public void Add(in ItemRecord record)
        {
            lock (_lock)
            {
                builder.Add(record);
            }
        }
    }
}
